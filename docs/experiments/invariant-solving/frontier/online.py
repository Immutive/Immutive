"""Compile one decision before an announcement and another one after it."""
from dataclasses import dataclass

import islpy as isl

from poly import PARAM, SET, relation


@dataclass
class Policy:
    before: isl.Set
    after: isl.Set
    spoiling: isl.Set
    hindsight: isl.Set
    possible_with_hindsight: isl.Set

    def requires_future(self):
        return self.possible_with_hindsight.subtract(self.before.params()).coalesce()


def variables(rule):
    if isinstance(rule, list):
        return set().union(*(variables(t) for t in rule[1:]))
    return {rule} if isinstance(rule, str) else set()


def problem(model, first, future, later, assumption):
    """Quantifier order is fixed. No future scenario may depend on either choice."""
    all_choices = relation(model, [first, future, later])
    names = model["axes"]
    if len({first, future, later}) != 3:
        raise ValueError("expected three distinct fields")
    axes = {k: v for k, v in names.items() if k != later}
    rules = model["rules"]
    if variables(rules[assumption]) & {first, later}:
        raise ValueError("scenario depends on the decisions")
    keep = [k + ext for k in axes for ext in (".min", ".max")] + [assumption]
    arena = relation({"axes": axes, "rules": {k: rules[k] for k in keep}}, [first, future])

    return arena, all_choices


def plan(model, first, future, later, assumption):
    arena, all_choices = problem(model, first, future, later, assumption)
    # The only existential choice *after* the announcement is 'later'.
    can_finish = all_choices.project_out(SET, 2, 1)
    failures = arena.subtract(can_finish)
    # Require a nonempty scenario set. An impossible forecast is not a guarantee.
    winning = arena.project_out(SET, 1, 1).subtract(failures.project_out(SET, 1, 1)).coalesce()
    eligible = winning.add_dims(SET, 2).set_dim_name(SET, 1, future).set_dim_name(SET, 2, later)
    n = all_choices.dim(PARAM)
    after = all_choices.intersect(eligible).move_dims(PARAM, n, SET, 0, 2)
    spoiling = failures.move_dims(PARAM, n, SET, 0, 1)
    # A clairvoyant planner can choose 'first' after seeing the future as well.
    hindsight = all_choices.move_dims(PARAM, n, SET, 1, 1)
    scenarios = arena.project_out(SET, 0, 1)
    missed = scenarios.subtract(can_finish.project_out(SET, 0, 1))
    offline = scenarios.params().subtract(missed.params())
    return Policy(winning, after, spoiling, hindsight, offline)


def partition(model, first, future, later, assumption):
    """Synthesize the longest safe prefix of the remaining forecast.

    Begin and Through are early observations. Require both to be possible.
    The examples have interval forecasts. No assumption may mention a decision.
    """
    if {"Begin", "Through", "Within"} & (model["axes"].keys() | model["rules"].keys()):
        raise ValueError("reserved field name")
    axes = {k: v for k, v in model["axes"].items() if k not in (first, future, later)}
    public = len(axes)
    axes.update(Begin="int", Through="int")
    axes.update({x: "int" for x in [first, future, later]})
    rules = model["rules"].copy()

    def endpoint(term, name):
        if isinstance(term, list):
            return [term[0], *(endpoint(t, name) for t in term[1:])]
        return name if term == future else term

    for name in ("Begin", "Through"):
        for suffix in (".min", ".max"):
            rules[name + suffix] = endpoint(rules[future + suffix], name)
    between = ["ConditionalAnd", ["LessThanOrEqual", "Begin", future],
               ["LessThanOrEqual", future, "Through"]]
    base = rules[assumption]
    both = ["ConditionalAnd", endpoint(base, "Begin"), endpoint(base, "Through")]
    rules["Within"] = ["ConditionalAnd", both, ["ConditionalAnd", base, between]]
    policy = plan({"axes": axes, "rules": rules}, first, future, later, "Within")
    # Treat Through as a choice and maximize it before choosing the action.
    # Each returned pair gives the next cut and a decision valid for that entire segment.
    cuts = policy.before.move_dims(SET, 0, PARAM, public + 1, 1)
    return cuts, policy.after


def one_bit(model, first, future, later, assumption):
    """Synthesize two actions, a question for an informed party, and a checked response.

    If actions a and b have a common spoiling future, no answer to a binary question
    can rescue that pair. Otherwise use a whenever possible and b for the rest.
    """
    if {"OptionA", "OptionB", "Signal"} & model["axes"].keys():
        raise ValueError("reserved field name")
    arena, relation_set = problem(model, first, future, later, assumption)
    n = arena.dim(PARAM)
    candidates = arena.project_out(SET, 1, 1)  # excludes empty forecasts
    bad = arena.subtract(relation_set.project_out(SET, 2, 1))
    # [a, u, b, v] with u=v, projected to [a, b].
    defeated = (bad.flat_product(bad).equate(SET, 1, SET, 3)
                .project_out(SET, 3, 1).project_out(SET, 1, 1))
    pairs = (candidates.flat_product(candidates).subtract(defeated)
             .set_dim_name(SET, 0, "OptionA").set_dim_name(SET, 1, "OptionB").coalesce())
    fixed = pairs.lexmin().flat_product(relation_set)  # [optionA, optionB, action, future, later]

    def responses(index):
        return fixed.equate(SET, index, SET, 2).project_out(SET, 0, 3)

    a, b = responses(0), responses(1)
    covered = a.project_out(SET, 1, 1).add_dims(SET, 1).set_dim_name(SET, 1, later)

    def tag(points, answer):
        return (points.insert_dims(SET, 0, 1).set_dim_name(SET, 0, "Signal")
                .fix_val(SET, 0, isl.Val.int_from_si(points.get_ctx(), answer)))

    selected = tag(a, 0).union(tag(b.subtract(covered), 1)).coalesce()
    question = selected.project_out(SET, 2, 1).move_dims(PARAM, n, SET, 1, 1)
    response = selected.move_dims(PARAM, n, SET, 0, 2)
    return pairs, question, response


def classification(model, roles, policy, pairs):
    """Return null outside nonempty forecasts; distinguish three levels and impossibility."""
    if "Need" in model["axes"]:
        raise ValueError("reserved classification field")
    scenarios = problem(model, *roles)[0].params()
    offline = policy.possible_with_hindsight
    blind, bit = policy.before.params(), pairs.params()
    if not (blind.is_subset(bit) and bit.is_subset(offline) and offline.is_subset(scenarios)):
        raise ValueError("information hierarchy violated")

    def mark(points, code):
        return (points.from_params().add_dims(SET, 1).set_dim_name(SET, 0, "Need")
                .fix_val(SET, 0, isl.Val.int_from_si(points.get_ctx(), code)))

    return (mark(scenarios.subtract(offline), -1).union(mark(blind, 0))
            .union(mark(bit.subtract(blind), 1)).union(mark(offline.subtract(bit), 2)).coalesce())

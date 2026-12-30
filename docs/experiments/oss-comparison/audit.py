"""Check the pre-draw census. --online also queries all upstream merged PR windows."""
import argparse
import csv
import json
import subprocess
from datetime import date, datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import urlencode


def records(filename):
    with Path(__file__).with_name(filename).open(encoding="utf-8", newline="") as stream:
        return list(csv.DictReader(stream))


def check(ok, value):
    if not ok:
        raise ValueError(value)


def online_numbers(repo, first, last):
    # A hard limit of 99 allows a single complete page for each recorded range.
    query = f"repo:{repo} is:pr is:merged merged:{first}..{last}"
    numbers = None
    for order in ("asc", "desc"):
        params = urlencode(dict(q=query, sort="created", order=order, per_page=100))
        result = json.loads(subprocess.check_output(["gh", "api", "search/issues?" + params]))
        found = {item["number"] for item in result["items"]}
        check(not result["incomplete_results"] and len(found) == result["total_count"] < 100, query)
        check(numbers is None or numbers == found, query)
        numbers = found
    return numbers


def audit(online):
    repositories = ("umbraco/Umbraco-CMS", "microsoft/PowerToys")
    windows = records("windows.csv")
    rows = records("population.csv")
    check({w["repository"] for w in windows} == set(repositories), "repositories")
    check({r["repository"] for r in rows} == set(repositories), "population")
    for repo in repositories:
        by_date = {}
        seen = set()
        for row in rows:
            if row["repository"] != repo:
                continue
            number = int(row["number"])
            when = datetime.strptime(row["merged_at"], "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)
            check(number > 0 and number not in seen, row)
            seen.add(number)
            check(0 <= int(row["cs"]) <= int(row["files"]), row)
            check(row["eligible"] in ("0", "1") and row["reason"].strip(), row)
            if row["eligible"] == "1":
                check(int(row["cs"]) > 0 and number not in (23127, 49854), row)
            by_date.setdefault(when.date(), set()).add(number)
        start = date(2026, 9, 1)
        for window in windows:
            if window["repository"] != repo:
                continue
            first, last = map(date.fromisoformat, (window["first"], window["last"]))
            check(first == start and first <= last, window)
            ids = set()
            while start <= last:
                ids.update(by_date.pop(start, set()))
                start += timedelta(days=1)
            check(len(ids) == int(window["count"]) < 100, window)
            if online:
                remote = online_numbers(repo, first, last)
                check(remote == ids, (window, sorted(ids ^ remote)))
        check(not by_date and start == date(2026, 12, 1), repo)
        for month in ("09", "10", "11"):
            group = [r for r in rows if r["repository"] == repo and r["merged_at"][5:7] == month]
            eligible = sum(int(r["eligible"]) for r in group)
            print(repo, month, len(group), eligible, len(group) - eligible)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--online", action="store_true", help="recheck IDs with the read-only GitHub CLI search")
    audit(parser.parse_args().online)

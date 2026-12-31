; #626. This independently checks an operational model, not an implementation.
; A cell identity abstracts one valid 4-byte Int32 location. All cells are
; identical or byte-disjoint. Three symbolic names are enough for a, b and
; an arbitrary location e in the frame proof.
(set-logic QF_AUFBV)
(define-sort I () (_ BitVec 32))
(define-sort L () (_ BitVec 2))
(define-sort Heap () (Array L I))
(declare-const pre Heap)
(declare-const a L)
(declare-const b L)
(declare-const e L)
(declare-const x I)
(define-fun A0 () I (select pre a))
(define-fun B0 () I (select pre b))
; Evaluate add.ovf as a signed 33-bit mathematical addition followed by a
; narrowing and sign-extension round trip. The sum of two signed 32-bit
; integers fits in a signed 33-bit integer.
(define-fun wide ((u I)) (_ BitVec 33) (bvadd ((_ sign_extend 1) u) (_ bv1 33)))
(define-fun narrow ((u I)) I ((_ extract 31 0) (wide u)))
(define-fun raises ((u I)) Bool (distinct (wide u) ((_ sign_extend 1) (narrow u))))
(define-fun step ((h Heap) (l L)) Heap
    (ite (raises (select h l)) h (store h l (narrow (select h l)))))
(define-fun post () Heap (step pre a))
(define-fun ret () I (select post b)) ; observed only under normal
(define-fun normal () Bool (not (raises A0)))
(define-fun max () I #x7fffffff)
(define-fun min () I #x80000000)
(define-fun plus1 ((u I)) I (bvadd u #x00000001))
; Counterexample queries. Unsat = theorem under the stated model.
(push 1)
(assert (distinct (raises A0) (= A0 max)))
(check-sat) ; expected unsat exact frontier
(pop 1)
(push 1)
(assert (and normal (or (distinct (select post a) (plus1 A0))
                        (not (bvsgt (select post a) A0))
                        (distinct ret (ite (= a b) (plus1 A0) B0)))))
(check-sat) ; expected unsat normal postcondition
(pop 1)
(push 1)
(assert (and (raises A0) (distinct pre post)))
(check-sat) ; expected unsat exception frame
(pop 1)
(push 1)
(assert (and (distinct e a) (distinct (select pre e) (select post e))))
(check-sat) ; expected unsat unrelated frame
(pop 1)
(define-fun f0 () Heap (store pre a x))
(define-fun f1 () Heap (step f0 a))
(push 1)
(assert (distinct e a))
(assert (or (distinct (select pre e) (select f1 e))
            (distinct (raises (select f0 a)) (= x max))
            (and (not (= x max)) (distinct (select f1 a) (plus1 x)))))
(check-sat) ; expected unsat F fresh copy
(pop 1)
(push 1)
(assert (= A0 max))
(assert (distinct (narrow A0) min))
(check-sat) ; expected unsat unchecked wrap
(pop 1)
(push 1)
(assert (and (distinct x max) (raises x)))
(check-sat) ; expected unsat safe short-circuit guard
(pop 1)
; Feasibility and mutation controls. Sat = a concrete witness exists.
(push 1)
(assert (and (= a b) normal (distinct ret B0)))
(check-sat) ; expected sat saved-b mutant for alias
(pop 1)
(push 1)
(assert (and (distinct a b) (= A0 B0) normal (distinct ret (plus1 A0))))
(check-sat) ; expected sat alias-by-value mutant
(pop 1)
(push 1)
(assert (and (= a b) (raises A0) (distinct post (store pre a (narrow A0)))))
(check-sat) ; expected sat wrapping store before throw mutant
(pop 1)
(push 1)
(assert (and (distinct a b) (raises A0) (= B0 min)))
(check-sat) ; expected sat distinct overflow is reachable
(pop 1)
(push 1)
(assert (and (distinct a b) (= A0 min) (= B0 max) normal (= ret max)))
(check-sat) ; expected sat distinct return may be max when a is min
(pop 1)

; A sent copy and one retry of the same key. The model tests the case where
; both arrive, since a missing delivery alone cannot cause two applications.
(set-logic QF_LIA)
(declare-const window Int)
(declare-const delay Int)
(declare-const retention Int)
(declare-const elapsed Int)
(declare-const original Int)
(declare-const retry Int)
(define-fun maxTicks () Int 9223372036854775807)
(define-fun duration ((x Int)) Bool (and (<= 0 x) (<= x maxTicks)))
(assert (duration window))
(assert (duration delay))
(assert (and (duration retention) (> retention 0)))
(assert (duration elapsed))

; Times relative to the initial authorization, in ticks. The delay cap must
; include all time from checking the clock to application at the receiver.
; Arrival sums use mathematical integers, even when above TimeSpan.MaxValue.
(assert (and (<= 0 original) (<= original delay)))
(assert (and (<= elapsed retry) (<= retry (+ elapsed delay))))

; Deduplication starts on first arrival and expires at exactly retention.
(define-fun firstArrival () Int (ite (<= original retry) original retry))
(define-fun lastArrival () Int (ite (<= original retry) retry original))
(define-fun duplicate () Bool (>= lastArrival (+ firstArrival retention)))
(define-fun inWindow () Bool (<= elapsed window))
(define-fun allow () Bool (and inWindow (< elapsed (- retention delay))))

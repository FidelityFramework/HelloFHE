(** HelloFHE Tier 3-4 Independent Rocq Auditor (#4, Fidelity.Cryptography#25).
    Consumes Tier 1-2 Clef ProofKernel bounds as mode-shift hypotheses and proves:
      1. Admitted clear range bounds & exact fixtures (0->0, 6->42, 100->10100, t=65537 fit).
      2. Exact BFV decoding margin (bfv_decode_margin_exact).
      3. Real unrelinearized 2->3 Square + padded Add + degree-2 Decrypt ciphertext phase algebra
         over (c0, c1, s, d0, d1, d2) expanding q * phase3 via q = t*Delta + rho to separate
         the exact Delta*(m^2 + m) signal, q-multiples, and explicit noise/rounding terms.
    Zero axioms, zero incomplete proofs, verified with rocqchk -norec and FSharp.Data.Rocq. *)

From Stdlib Require Import ZArith Lia.
Open Scope Z_scope.

(** Section 1: Clear arithmetic range & fixture theorems (consuming Tier 2 guard 0 <= x <= 100). *)

Definition hellofhe_poly (x : Z) : Z := x * x + x.

Theorem arithmetic_admitted_bounds :
  forall x : Z, 0 <= x <= 100 -> 0 <= hellofhe_poly x <= 10100.
Proof.
  intros x [Hlo Hhi].
  unfold hellofhe_poly.
  assert (Hsq_lo : 0 <= x * x) by nia.
  assert (Hsq_hi : x * x <= 10000) by nia.
  lia.
Qed.

Theorem arithmetic_fixtures_exact :
  hellofhe_poly 0 = 0 /\
  hellofhe_poly 6 = 42 /\
  hellofhe_poly 100 = 10100 /\
  hellofhe_poly 101 > 10100.
Proof.
  unfold hellofhe_poly; lia.
Qed.

Theorem bfv_hello_fhe_t65537_admits_all_outputs :
  forall x : Z, 0 <= x <= 100 -> 0 <= hellofhe_poly x < 65537.
Proof.
  intros x Hx.
  pose proof (arithmetic_admitted_bounds x Hx).
  lia.
Qed.

(** Section 2: Exact BFV decoding margin & unrelinearized 2->3 Square + padded Add + degree-2 Decrypt algebra. *)

Definition bfv_round_nearest (num den : Z) : Z :=
  (2 * num + den) / (2 * den).

Theorem bfv_decode_margin_exact :
  forall q t m v : Z,
    1 < t ->
    t < q ->
    0 <= m < t ->
    let delta := q / t in
    let rho := q mod t in
    let err_num := t * v - rho * m in
    - q < 2 * err_num < q ->
    bfv_round_nearest (t * (delta * m + v)) q = m.
Proof.
  intros q t m v Ht Hq Hm delta rho err_num Hmargin.
  unfold bfv_round_nearest.
  assert (Hdiv : q = t * delta + rho).
  { subst delta rho. apply Z_div_mod_eq_full. }
  assert (Hident : t * (delta * m + v) = m * q + err_num).
  { subst err_num. nia. }
  rewrite Hident.
  assert (Hnum : 2 * (m * q + err_num) + q = m * (2 * q) + (2 * err_num + q)) by lia.
  rewrite Hnum.
  rewrite Z.div_add_l by lia.
  assert (Hrem : (2 * err_num + q) / (2 * q) = 0).
  { apply Z.div_small. lia. }
  lia.
Qed.

(** Unrelinearized 2->3 Square + padded Add algebraic identity (FHE-ADL-S02):
    Given a 2-component ciphertext (c0, c1) with phase2 = c0 + c1*s, exact lifted 2->3 Square
    computes (d0, d1, d2) with rounding residuals (e0, e1, e2):
      q * d0 = t * c0^2 + e0,  q * d1 = 2 * t * c0 * c1 + e1,  q * d2 = t * c1^2 + e2.
    Padded Add computes (d0 + c0, d1 + c1, d2). Then degree-2 decryption phase3 satisfies:
      q * phase3 = t * phase2^2 + q * phase2 + (e0 + e1*s + e2*s^2). *)
Theorem bfv_unrelin_square_add_phase_identity :
  forall q t c0 c1 s d0 d1 d2 e0 e1 e2 : Z,
    q * d0 = t * (c0 * c0) + e0 ->
    q * d1 = 2 * t * c0 * c1 + e1 ->
    q * d2 = t * (c1 * c1) + e2 ->
    let phase2 := c0 + c1 * s in
    let phase3 := (d0 + c0) + (d1 + c1) * s + d2 * (s * s) in
    q * phase3 = t * (phase2 * phase2) + q * phase2 + (e0 + e1 * s + e2 * (s * s)).
Proof.
  intros q t c0 c1 s d0 d1 d2 e0 e1 e2 Hd0 Hd1 Hd2 phase2 phase3.
  subst phase2 phase3.
  assert (Hlin : q * ((d0 + c0) + (d1 + c1) * s + d2 * (s * s))
                 = (q * d0) + (q * d1) * s + (q * d2) * (s * s) + q * (c0 + c1 * s)) by ring.
  rewrite Hlin, Hd0, Hd1, Hd2.
  ring.
Qed.

(** Full algebraic separation of signal Delta*(m^2 + m), q-multiples, and exact noise/rounding
    terms for unrelinearized 2->3 Square + padded Add over Z, consuming bfv_unrelin_square_add_phase_identity
    and q = t*Delta + rho. *)
Theorem bfv_unrelin_phase_expansion_exact :
  forall q t c0 c1 s d0 d1 d2 e0 e1 e2 m v K : Z,
    1 < t ->
    t < q ->
    let delta := q / t in
    let rho := q mod t in
    c0 + c1 * s = delta * m + v + q * K ->
    q * d0 = t * (c0 * c0) + e0 ->
    q * d1 = 2 * t * c0 * c1 + e1 ->
    q * d2 = t * (c1 * c1) + e2 ->
    let phase3 := (d0 + c0) + (d1 + c1) * s + d2 * (s * s) in
    let e_round := e0 + e1 * s + e2 * (s * s) in
    let q_carry := q * t * K * K + 2 * q * K * m + q * K in
    let scaled_noise :=
      q * (2 * t * K * v + 2 * m * v + v - 2 * rho * K * m)
      + (t * v * v - 2 * rho * m * v - rho * delta * m * m + e_round) in
    q * phase3 = q * (delta * hellofhe_poly m + q_carry) + scaled_noise.
Proof.
  intros q t c0 c1 s d0 d1 d2 e0 e1 e2 m v K Ht Hq delta rho Hph2 Hd0 Hd1 Hd2 phase3 e_round q_carry scaled_noise.
  assert (Hdiv : q = t * delta + rho).
  { subst delta rho. apply Z_div_mod_eq_full. }
  assert (Htd : t * delta = q - rho) by lia.
  clearbody delta rho.
  pose proof (bfv_unrelin_square_add_phase_identity q t c0 c1 s d0 d1 d2 e0 e1 e2 Hd0 Hd1 Hd2) as Hid.
  cbv zeta in Hid.
  unfold phase3, q_carry, scaled_noise, e_round, hellofhe_poly.
  rewrite Hid, Hph2.
  assert (Hexpand :
    t * ((delta * m + v + q * K) * (delta * m + v + q * K)) + q * (delta * m + v + q * K) + (e0 + e1 * s + e2 * (s * s))
    = (t * delta) * delta * m * m
      + 2 * (t * delta) * m * v
      + 2 * (t * delta) * q * K * m
      + t * v * v + 2 * t * q * K * v + t * q * q * K * K
      + q * delta * m + q * v + q * q * K
      + (e0 + e1 * s + e2 * (s * s))) by ring.
  rewrite Hexpand; rewrite !Htd.
  ring.
Qed.

(** End-to-end exact recovery of m^2 + m from any degree-2 phase3 congruent to Delta*(m^2+m) + v_total (mod q)
    when m in [0, 100], t > 10100, and |2*(t*v_total - rho*(m^2+m))| < q.
    Note: Bounding v_total over Z[X]/(X^N+1) for N=8192 is checked by BfvScale.evaluateDepth1Profile
    and remains in Open (OPEN-BFV-NOISE-BOUND-ROCQ). *)
Theorem bfv_unrelin_decode_under_margin :
  forall q t m phase3 K_out v_total : Z,
    0 <= m <= 100 ->
    10100 < t ->
    t < q ->
    let y := hellofhe_poly m in
    let delta := q / t in
    let rho := q mod t in
    phase3 = delta * y + v_total + q * K_out ->
    - q < 2 * (t * v_total - rho * y) < q ->
    bfv_round_nearest (t * (phase3 - q * K_out)) q = y.
Proof.
  intros q t m phase3 K_out v_total Hm Ht Hq y delta rho Hphase Hmargin.
  assert (Hsub : phase3 - q * K_out = delta * y + v_total) by lia.
  rewrite Hsub.
  assert (Hy : 0 <= y <= 10100) by (apply arithmetic_admitted_bounds; exact Hm).
  apply bfv_decode_margin_exact; lia.
Qed.

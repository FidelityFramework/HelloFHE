# Tier 1-4 proof instrumentation

[Documentation index](README.md)

HelloFHE must expose the derivation from the Clef source through the PSG and the MLIR/SMT seam to the accepted realization. The library supplies checked arithmetic laws and relational rules; the compiler derives their use-site obligations from the actual program. Application authors do not reproduce the proof at each call.

Use Fidelity.Cryptography's [Clef proof plan](../../Fidelity.Cryptography/docs/clef-proof-plan.md) and [verification requirements](../../Fidelity.Cryptography/docs/verification.md), together with Composer's [proof-composition architecture, lines 1-70](https://forge.spkez.dev/FidelityFramework/Composer/src/commit/ee0e581706549ac1881b0dfd8015cb9221312dea/docs/Proof_Composition_Architecture.md#L1-L70). These documents specify theorem admission, participant identity, mode shifts and transitive premises. Use those mechanisms for the instrumentation below.

## Modular addition

The first kernel is modular addition, with a checked producer supplying each operand bound:

```text
q > 1
0 <= a < q, 0 <= b < q
s = a + b                    exact, with capacity through 2q - 2
r = s mod q
------------------------------------------------------------
0 <= r < q, and r is congruent to a + b modulo q
```

The demonstration should show the actual `a`, `b`, `q`, widened `s`, reduction and result as participants in one joint obligation. Prove that the selected Clef representation covers the intermediate; do not let machine wraparound silently replace the specified addition. This extends the library's [existing modular-law scaffold](../../Fidelity.Cryptography/proofs/README.md), using the BFV modulus and the actual operation instance.

Next admit negacyclic polynomial multiplication. For coefficient lifts bounded in absolute value by `B`, a schoolbook product coefficient is bounded by `N * B * B` before any additional cross-term factor. Retain the signed fold at `X^N = -1`, actual accumulator bounds, exact capacity and reduction semantics. BFV's scale/round kernel then needs its specified lifted inputs, rounding convention, widened products and error relation. The modular-addition proof does not automatically justify either of these operations.

For a multi-limb profile, register the applicable Chinese remainder correspondence between the selected coprime limb basis and the reference coefficient ring. Connect basis extension, reconstruction and scale/round to their exact input ranges and rounding rule. The required proof depends on the chosen multiplication variant; derive its intermediate bounds rather than importing a bound from a different representation.

## The tiered workload

| Tier | HelloFHE judgments | Instrumentation to inspect |
| --- | --- | --- |
| 1 | Admitted key purposes, context/parameter relationships, coefficient representation, input/output shapes and resource-use rules | Structural derivations tied to the actual Clef values and PSG participants; source locations and admitted interpretations |
| 2 | Array access, loop extents, scratch capacity, intermediate widths, modular-reduction premises and local rounding conditions | Generated verification conditions, selected supported theory, solver/checker dependencies and source-linked outcomes |
| 3 | Modular and polynomial laws, BFV encoding/decryption laws and the selected noise-correctness theorem under its premises | Registered law identity, exact substitutions, theorem instance and every premise consumed at the operation |
| 4 | Scalar/optimized realization correspondence, sampler-distribution relations, compiler preservation and selected leakage/security-game judgments | Relational annotations/rule instances, observation model, coupling or computational assumptions, quantitative bounds and checked derivation |

A tier classifies a judgment. A routine can require judgments from several tiers. Tier 2 range evidence may supply a Tier 4 premise directly. Tier 4 has the wider relational remit; this workload exercises selected arithmetic-realization, probabilistic and leakage relations. Record the selected scheme's hardness assumption explicitly.

## PSG instrumentation

Extend the owning CCS/Baker obligation and evidence records. Keep the operation, operands, representation, parameter profile, bound producers, region/lifetime facts and governing theorem in the same hypergraph relation. For encryption and evaluation, retain the plaintext encoding relation, ciphertext component count, source polynomial identity and symbolic noise model. A two-component input and three-component result must not acquire a two-component-only decryption theorem by a textual name match.

Expose the following information through the existing source-linked proof inspection surface:

- Source/revision and PSG operation/hyperedge identity, with every participant's role.
- The obligation, declared mode/stage, law or derivation identity and exact parameter substitution.
- Premise producers and their dependency closure, including target arithmetic and admitted randomness premises.
- Discharge status and evidence identity; unresolved, unsupported and refuted obligations remain distinguishable.
- The authorized lowering edge and correspondence to its receiving representation.

Generate these views from compiler-owned facts. A hand-maintained JSON checklist is insufficient. Instrumentation records program identities, public parameters and symbolic facts; it must not dump keys, sampled secrets, random seeds or client plaintext values.

## SMT lowering through MLIR

Alex witnesses the settled PSG and carries the obligation/evidence correspondence into the admitted MLIR form, including the SMT carrier for the supported local conditions. Retain source/PSG identity and scope with each condition. Standard computation dialects carry the program structure; the middle end does not rediscover encryption semantics, operand bounds or ownership.

For the modular-addition slice, inspect the actual lowered arithmetic and the corresponding precondition/negated-postcondition query. Linear integer facts can discharge suitable extent and capacity premises. Bounded bit-vector arithmetic can express selected machine-width multiply/reduction checks. The chosen theory and encoding must match the claim; an unbounded integer proof cannot silently stand for an overflowing machine operation. Full ring correctness, probabilistic relations and cryptographic games do not become quantifier-free arithmetic merely because the local carrier is SMT.

A preservation-certified edge transports its checked evidence. Otherwise re-dispatch the affected obligation against the lowered form at the matching scope. Record the checker, semantic connection and proof dependencies for each result. A timeout, unsupported query or missing semantic correspondence blocks the dependent commitment. Do not erase it while retaining the program artifact as accepted.

For the deployment observer model, identify which client messages, errors, retries and timing observations are visible to the Worker, evaluator or another adversary. State which observations can depend on decryption and prove or otherwise justify the selected non-disclosure claim under that model. Tie the selected sampler distributions, modulus representation and square/add noise premises to their actual implementation and profile. Functional decryption checks do not establish these confidentiality or correctness assumptions.

The Falcon fixed-point case provides a second workload for the same proof architecture. Its key-dependent checks, magnitude bounds, numerical precision, sampler-distribution argument and lowered constant-time behavior have different domain laws from BFV's ring, scaling and noise-correctness laws. CCS/Baker should connect each workload's actual premises to the values and operations that consume them. Alex carries the settled evidence correspondence; preservation or scoped re-dispatch connects it to the chosen MLIR and artifact. See [02](02-first-party-cryptography.md#falcon-fixed-point-and-post-quantum-fhe).

Investigate format selection as a joint constraint over scale, range, intermediate width, rounding, required error and target operations. A chosen fixed iteration count is one premise for a timing argument, not a complete constant-time proof. Examine lowered branches, memory access and target instruction behavior under the declared observer model. Probabilistic tails, cryptographic assumptions and measured timing remain identified separately from deterministic arithmetic proofs.

## A connected Falcon-to-HelloFHE proof path

The fixed-point Falcon work gives HelloFHE a concrete way to organize a larger cryptographic judgment. The individual claims are different, but each needs a chain connecting mathematical assumptions to a running artifact. The following map identifies what each domain contributes and how the compiler can compose it.

| Connection | Falcon signing investigation | HelloFHE BFV investigation |
| --- | --- | --- |
| Admission | Candidate-key checks establish the particular key-dependent premises required by the signer analysis. | The client and evaluator admit the selected scheme, parameter profile, encoding, component form and required public material. The client admits the clear input before encryption. |
| Numerical range | Bounds cover the signing intermediates subject to the paper's stated probability conditions. | Operand, polynomial, basis-conversion and multiplication intermediates require bounds for the selected variant. Noise after square and add must satisfy its decoding premise. |
| Precision | Fixed-point approximation and sampler error must meet the signature scheme's distribution and security requirements. | BFV's exact plaintext relation needs its specified scale/round operation. A fixed-point kernel approximation, if used, adds an error obligation to that relation. |
| Security | Signature security, random sampling and leakage assumptions concern the particular signer and key handling. | Ring-LWE and sampler assumptions, confidentiality, key custody and client-visible decryption reactions concern the chosen FHE and protocol profile. |
| Artifact | Target operations must preserve the admitted numerical and leakage claims. | The same preservation question applies to the modular kernels, sampler, decode path and authenticated service boundary. |

The compiler's contribution is to preserve the **connection**, not to replace the underlying cryptographic theorem. For example, when a BFV square consumes a coefficient array, its PSG relationship can connect the array's identity and representation to the profile, input bounds, intermediate capacity and instantiated multiplication law. The following add consumes the square and original input, including their different component counts. The decryption judgment connects the three-component output and client's secret state to the same context and the selected noise premise. Each relationship names the actual source participants and its evidence dependencies.

For the worked Barrett limb in [04](04-cache-aware-compilation.md#worked-fixed-point-example-one-barrett-limb), the evidence chain is more local:

1. A public profile supplies the modulus, limb width and precomputed reciprocal; the input operation supplies operand bounds.
2. The quotient-estimate law consumes those premises and establishes the candidate remainder range `0 ≤ r_prime < 3q`.
3. Width obligations cover the exact products, shifts, comparisons and corrections in the chosen representation.
4. The modular law identifies the corrected output with the input product modulo `q`.
5. A lowering or relational argument connects those operations and bounds to the selected scalar or vector artifact. A target-specific leakage argument treats the correction and multiplication under the declared observer model.

Those steps are composed at the applicable scope. A proof of the quotient estimate is not a proof that the emitted comparison is constant time. A test of the emitted comparison is not, by itself, a proof of the BFV noise theorem. The value of the PSG is that the links among these claims, and their dependencies on the actual program and target, are made explicit enough to inspect and revalidate when a participant changes.

### Deterministic, probabilistic and computational premises

Record the kind of each premise in the theorem instance. A deterministic range law can establish that a given product fits a widened word for every admitted operand. A probabilistic statement may bound the chance that a specified sampler or noise variable exceeds an allowed region. A computational security assumption states an adversary model and an assumed hard problem at specified parameters. A measurement records what happened for a workload on an artifact and target. These forms can support a combined engineering argument, but one does not silently discharge another.

For example, if a sampler is changed to reject values outside a bound, prove or cite the distribution relation for the exact rejection procedure and include any variable-time or retry behavior in its observer model. Alternatively, an unbounded sampler may support a probabilistic correctness statement with an explicit tail. Select the route based on the scheme specification and security analysis. Do not infer that a measured maximum establishes a universal bound or that a numerical tail probability alone establishes post-quantum security.

### A source rewrite and its evidence

`x*x+x` and `x*(x+1)` are equal in an appropriate ring, but a compiler transformation must justify more than the algebraic identity. It must establish the source evaluation and effect conditions, encoding of the added constant, evaluation order where observable, ciphertext component and resource behavior, and the resulting noise and representation premises. A CCS/Baker-owned transformation can be considered when those obligations and any required relational evidence are satisfied. If the source or realized artifact changes, invalidate or transport the corresponding evidence according to the actual transformation. A backend must not assume the new circuit is covered by the old circuit's proof merely because both return 42 for input 6.

The inspection record joins the Clef source, PSG participants, lowered operation/condition, theorem or checker dependencies and final artifact identity. Generated Rocq material belongs to the managed proof pipeline. Retained traces describe that chain for diagnostics. They neither authorize the program nor become runtime tags inside ciphertext.

## Failure cases

| Deliberate change | Required evidence consequence |
| --- | --- |
| Remove an operand's range-producing guard or contract | Its consumer loses the premise; admission cannot reuse the old modular-law instance |
| Narrow the sum or polynomial accumulator below its bound | The representation/overflow obligation fails or remains unresolved; no silent truncation |
| Replace negacyclic subtraction at the fold with addition | The polynomial-law/realization comparison distinguishes the changed ring operation |
| Change a BFV scale or rounding boundary | The instantiated correctness relation and affected lowering evidence must be re-established |
| Reduce an intermediate before a required lift or scale/round step | Check the selected multiplication law and intermediate-range premises; use a constructed counterexample or an undischarged obligation to distinguish an invalid ordering |
| Substitute a different parameter/encoding or component count | Context/shape relations and dependent theorem instances are invalidated |
| Change sampling or make a secret control a branch/address | The distribution/leakage judgment is re-established under the declared model; round-trip success cannot satisfy it |
| Drop an obligation, swap operand correspondence or reuse stale evidence during lowering | The source/PSG/MLIR/artifact binding check refuses the commitment |
| Retire a coefficient region while a deferred computation still borrows it | Resource/lifetime and lowered-realization evidence no longer establish the operation |

The first acceptance increment executes the modular-addition positive case and its range/width/binding mutations. It then grows to polynomial multiplication, BFV scale/round, sampling and the full greeting. Each increment reports generated obligations, discharged evidence and residuals together. The expected result `42` must be accompanied by that evidence.

Investigate an isolated test-only decryption-reaction oracle as a negative control. Use a deliberately insecure fixture and a test-owned key to establish whether the specified attacker-visible result allows a secret-dependent distinction. Keep the construction and observations inside the test harness. The production claim must account for the actual authentication boundary and observable messages, retries and timing; a finite negative test alone cannot prove the absence of a reaction channel.

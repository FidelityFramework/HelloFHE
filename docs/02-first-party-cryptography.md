# First-party Clef cryptography

[Documentation index](README.md)

## First-party scheme and custody boundary

Use a first-party BFV implementation in Clef, initially with scalar constant-polynomial encoding. The application circuit remains exact integer square/add, at multiplicative depth one. Its admitted inputs are `0..100`, outputs `0..10100`. Packing and approximate CKKS arithmetic are separate later realizations.

Select the ciphertext modulus, ring dimension and secret/error distributions together from a named specification and security profile. Plaintext modulus `t` must cover the output encoding; intermediate representability and noise correctness need their own bounds. For the arithmetic example `N=8192`, `t=65537`, select the ciphertext modulus and distributions to satisfy the security and noise bounds. Use the scheme's specified sampler. Keep test-sized arithmetic fixtures separate from the execution profile.

Record the chosen modulus representation, including its limb or multiprecision layout, with the secret and error distributions, entropy source, security estimate and scheme-specific correctness bound. Instantiate the noise argument for fresh encryption, the unrelinearized square and the subsequent addition, including the degree-two decryption relation. The scalar reference must represent every selected modulus and widened intermediate exactly; scalar describes the algorithm, not a requirement that the entire modulus fit in one machine word. If the selected representation uses RNS, establish its correspondence with the reference ring and the selected scale/round procedure.

For the illustrative `N=8192`, `t=65537` profile, investigate whether a modulus admitted by the selected security and noise bounds fits the target's single-word representation. Compare exact multiprecision and multi-limb scalar implementations if it does not. Calculate the actual bound from the chosen BFV variant and distributions, including the full square/add decryption relation. A successful example with `6` is not a substitute for the parameter-wide correctness argument. A conservative worst-case bound, a probabilistic bound and a measured noise observation answer different questions; record the premises and conclusion of each.

Seed the execution sampler from an admitted cryptographic entropy source. Define how independent encryption randomness is generated and how sampler state is protected against reuse, duplication and rollback. A reproducible test profile can use deterministic randomness under a separate test-only contract; it must not be admitted as a production entropy source. Name which sampler and distribution assumptions enter the security and correctness arguments.

The [Security Guidelines for Implementing Homomorphic Encryption](https://eprint.iacr.org/2024/463) distinguish parameters for security, correctness and performance. Record all three for the selected variant, including the exact source/version and supported distribution assumptions. These external results inform the premises. Our proof development must establish the Clef implementation's relation to that specified scheme under those premises.

The existing FHE research's [bounds inventory](../../arxiv-papers/research/FHE-modeling/03-bounds-as-witnesses.md) covers the wider derivation program. Name the chosen scheme's actual hardness and evaluation-key assumptions in the profile; do not inherit a generic Module-LWE label without checking the scheme.

## Falcon, fixed point and post-quantum FHE

[Fixing on Falcon](https://clef-lang.com/blog/fixing-on-falcon/) develops a related compiler objective: key-admission checks establish scheme-specific premises, arithmetic formats are selected from magnitude and precision requirements, and those relationships are carried through lowering to the artifact. The fixed-point Falcon research supplies an instructive example of how numerical error and the distribution of a sampler enter a security argument. See [PQShield's account of the research](https://pqshield.com/falcon-without-floating-point/) and the [fixed-point scaffolding preprint](https://arxiv.org/abs/2606.02854).

Apply that method to HelloFHE by treating the selected BFV parameters, sampler distributions, intermediate capacity, rounding and noise bounds as connected premises. Key and context admission validates the public and client-held conditions applicable to the selected scheme. It does not make secret-dependent facts public, and a finite set of checks does not prove an unbounded sampler bound. State whether a premise is deterministic, probabilistic or an external cryptographic assumption, together with its scope and any failure probability.

BFV's integer-message semantics concern exact arithmetic modulo the selected plaintext modulus. Its multiplication still requires the selected variant's scaling, rounding, representation and noise argument. Those obligations are not the same as Falcon's fixed-point Gaussian-sampling proof. When an implementation uses fixed-point approximations for an FHE kernel or a later approximate scheme, give each approximation its own scale, rounding, error and distribution contract and connect it to the scheme-specific correctness and security results. Do not add approximate fixed-point behavior to the initial BFV contract merely because Falcon uses it.

Clef's negative and fractional type work suggests a way to express scale relationships as typed evidence: addition requires compatible scales; multiplication composes scales; conversion or rescaling names its rounding and error. Investigate how CCS/Baker can settle these relationships jointly with value ranges, storage widths and domain laws. The exponent algebra supplies useful structure, but it does not alone prove absence of overflow, a sampling distribution, a noise bound or target timing. [03](03-proof-instrumentation.md) specifies how those claims enter the proof path.

Ring-LWE-based FHE is already a candidate for post-quantum confidentiality under its stated computational assumptions and selected parameters. Security estimates and implementation behavior require separate analysis; a correct encrypted `6 → 42` result is not a post-quantum security proof. Falcon/FN-DSA is a signature scheme, so its role in this system is authentication or signing, not homomorphic encryption. A deployment can investigate post-quantum signatures for the client and evaluator message envelope alongside first-party BFV, with distinct keys, assumptions, failure behavior and proof obligations. Authentication alone neither proves the evaluator's computation nor changes the FHE scheme into a chosen-ciphertext-secure encryption scheme.

### One compiler pattern, two cryptographic arguments

The useful connection to Falcon is a sequence of obligations rather than a claim that the schemes use the same mathematics:

1. **Choose the mathematical realization.** Name the Falcon signer or BFV variant, its operation, parameters and distributions. Record which external security result applies to that exact choice.
2. **Establish admission premises.** Identify what can be checked from public parameters, what the client checks while holding a secret, and what is a probabilistic or computational assumption. Bind each accepted premise to its context and intended use.
3. **Derive the numerical implementation.** Choose ranges, scales, representations, widths and rounding from the operations and their premises. Account for intermediate values, not just the final stored result.
4. **Connect numerical behavior to the scheme.** For Falcon, this includes the consequences of numerical error for its sampler and signature-security argument. For BFV, it includes ring correspondence, scaling and rounding, and enough decoding margin after the selected homomorphic circuit.
5. **Preserve the judgment through realization.** Relate the source operations and their premises to the settled PSG, the witnessed operations and the delivered binary under the selected target and observer model.

The Falcon study's candidate-key checks are an example of a check establishing particular key-dependent magnitude premises. Its signing bounds retain probability conditions and its precision assessment includes empirical work. HelloFHE must derive its own BFV premises. Rejection sampling is one candidate for obtaining a bounded error distribution, but it changes the sampled distribution and can introduce variable-time behavior. Specify its exact distribution, rejection policy, leakage model and distance or security relation before making it a premise. A fixed iteration count or an accepted key is not a complete cryptographic or timing argument by itself.

The initial BFV circuit uses one ciphertext square and one addition. Its plaintext contract is an integer result modulo `t`, with the client-admitted input range ensuring that the intended clear result is represented as the corresponding ordinary integer. Falcon's fractional-scale analysis enters BFV when a particular implementation chooses a scaled reciprocal or other approximation inside a kernel. The application-level BFV encoding does not thereby become approximate CKKS arithmetic. A later CKKS profile needs its own scale propagation, approximation error and target evidence.

### A parameter record that the circuit can consume

Represent the selected BFV profile as a connected set of facts, rather than a modulus chosen in isolation:

| Participant | Decision and evidence |
| --- | --- |
| Scheme and encoding | Exact BFV variant, source specification, polynomial ring, scalar or packed encoding, and rounding convention. |
| Plaintext and ciphertext domains | `N`, `t`, ciphertext modulus or RNS basis, and the supported component and representation forms. |
| Keys and sampling | Secret distribution, encryption mode, error and ephemeral distributions, entropy contract, and any evaluation keys actually used. |
| Security | Named hardness assumptions, target security and estimate, including the distribution and estimator or standard revision on which it depends. |
| Correctness | Message range, fresh encryption noise, square and addition bounds, decryption relation and any deterministic or probabilistic failure bound. |
| Realization | Limb widths, exact intermediate capacity, scale/round implementation, required target operations and retained lowering evidence. |

For the unrelinearized circuit, a two-component input produces a three-component square. The addition treats the missing third input component as zero. Decryption of the result must use the selected scheme's three-component relation, including its degree-two secret term. Whether a single machine-word modulus is sufficient is a result of the selected security and correctness premises, not a property of the word `scalar`. A scalar reference may use multiprecision or RNS storage when its admitted profile needs it.

The original Fan–Vercauteren construction is a primary reference for the scheme and its noise analysis. An RNS realization introduces additional basis and rounding contracts, illustrated by the work of Halevi, Polyakov and Shoup. Select and record the variant before instantiating either analysis: [Somewhat Practical Fully Homomorphic Encryption](https://eprint.iacr.org/2012/144) and [An Improved RNS Variant of the BFV Homomorphic Encryption Scheme](https://eprint.iacr.org/2018/117).

### Decode margin: a small arithmetic fixture

The following fixture explains why scale, rounding and error belong in the same obligation. It is **not a secure FHE parameter set** and does not establish a BFV multiplication bound. Let `t=17`, `q=173`, `Δ=floor(q/t)=10`, and `ρ=q−tΔ=3`. Take a scalar encoded value `m=6` and an illustrative accumulated error `v=2`. Before decoding, the representative is `Δm+v=62`. Decoding by nearest-integer rounding gives:

```text
round(t × 62 / q) = round(1054 / 173) = 6

decode error before rounding
  = t(Δm + v)/q − m
  = (t·v − ρ·m)/q
  = (34 − 18)/173
```

For this representative, the exact condition `|t·v − ρ·m| < q/2` keeps the value within half an integer of `m`; a declared tie rule handles equality. The more conservative bound `t·|v| + ρ·|m| < q/2` is sufficient under these stated assumptions. A real BFV theorem must additionally account for the selected ring representatives, modular wrapping, component relation, multiplication scaling and the actual distribution or bounds on its error. This fixture isolates one decoding step so a proof and test can agree about what that step claims.

### Falcon and FHE keys serve different purposes

In the target deployment, the client owns the FHE secret key and decrypts the returned ciphertext. Public parameters and any required evaluation material are admitted to the evaluator. A client signing key and evaluator signing key authenticate their respective message directions if the selected protocol uses signatures. These keys have separate purposes, lifetimes and algorithms. A post-quantum signature can authenticate an envelope under its own assumptions; BFV confidentiality rests on the selected FHE construction and parameters. Neither relationship alone establishes that the remote evaluator executed the promised circuit. [05](05-actor-lifecycle-and-storage.md) defines the envelope and trust-boundary experiment.

Fidelity.Cryptography owns the Clef scheme implementation, arithmetic laws, sampler contracts, encodings and evidence. Implement the cryptography in those library modules. A source library dependency is selected when that implementation and its contracts are available. The application call records consume the admitted operations and retain the same arithmetic expression.

| First-party operation | Preconditions | Result and ownership |
| --- | --- | --- |
| Create client state | Validated public parameter profile and approved randomness source | Client-owned secret key, public encryption material and any evaluation material required by the selected realization |
| Encode and encrypt | Scalar input admitted under the constant-polynomial encoding; later packed realization also admits every lane, length at most `S` and fixed padding | Ciphertext; plaintext staging retired on the client after native completion |
| Load worker session | Matching profile, key-set identity and bounded evaluation material | Read-only public context and evaluation material; no secret key or decrypt operation |
| Evaluate selected circuit | Compatible ciphertext, source/circuit identity and valid resource reservation | Independently owned output ciphertext or explicit failure |
| Serialize/deserialize | Versioned codec, bounded total and expanded lengths, matching context | Owned carrier with checked extents; malformed input rejected before evaluation |
| Decrypt and decode | Client holds matching key; accepted reply binding | Client-owned clear result; no worker decryption or remote noise-budget oracle |
| Destroy/release | No outstanding native use, alias or completion callback | Exactly one release through the matching allocator; secret-state clearing follows its stronger contract |

The table specifies the operation contracts. Keep the evaluator's operation set smaller than the client's. Clef public caches, working regions and sampler state must respect session and concurrency isolation. Warm permitted public tables during session setup, before timed serving.

Keep decrypted values, equality checks and failure details within the client trust boundary. The synchronous demonstration's result and exit codes are for a trusted local observer. Before allowing a remote peer to influence returned ciphertexts, define which client observations, response messages, retries and timings the peer can see, and prevent decryption-dependent reactions under that deployment's threat model. Authenticate the result and bind it to the admitted context, invocation and computation before decrypting. FHE confidentiality does not itself authenticate a ciphertext or provide chosen-ciphertext security.

For the first evaluation, preserve the two-component encrypted input, compute a three-component BFV square into separate storage, add the original with a zero third component, and return the three-component result. The first-party decryptor interprets that declared component count. A later relinearized realization must establish the same plaintext relation. Square-in-place must not destroy the input still needed by the addition. Derive these operations from the source branch so the application formula has one definition.

The initial add contract accepts a three-component square and a compatible two-component input at the same admitted context, modulus and coefficient representation. It treats the missing third input component as zero and returns an independently owned three-component result. The unrelinearized evaluator needs the public parameters and tables required by its chosen realization; determine its exact public inputs from the operation contracts. Do not require relinearization keys for this circuit unless the selected realization actually performs key switching.

Compare client public-key encryption with secret-key encryption for the initial client-owned-key scenario. For each option, state who is allowed to encrypt, the sampled values and fresh-noise relation, the required public material, the custody boundary and the selected security assumptions. Select a mode as part of the admitted profile. Adding relinearization later introduces evaluation-key material and requires the corresponding key-generation, secrecy and security assumptions to be stated for that realization.

## Build the cryptographic implementation in Clef

[08: OpenFHE study and attribution](08-openfhe-study-and-attribution.md) identifies the local reference revisions, BFV excerpts and the specific lessons used in this first-party plan.

Implement arithmetic, sampling, encoding, encryption, evaluation and decryption in Fidelity.Cryptography. Study OpenFHE and published algorithms as references. The implementation and proof targets are the Clef sources; C/C++ cryptographic libraries are excluded from this path.

Start with scalar coefficient arrays and public bounded loops. Use an admitted BFV specification and one fixed-depth circuit. Implement coefficient arithmetic, negacyclic polynomial multiplication, the specified scale/round operation, randomness and sampling, key generation, constant-polynomial encoding, encryption and decryption in Clef. Use the scalar implementation as the baseline for later NTT, RNS and packed realizations. Schoolbook polynomial multiplication is slower but gives the initial proof and comparison target for later optimized Clef kernels.

For this one multiplication, the baseline can retain the three-component square and decrypt it using the declared degree-two secret-key polynomial. Addition pads the original two-component ciphertext with a zero third component. This removes relinearization/key-switch code from the first increment without weakening the selected security profile. Its component-count and decryption relation must be established for the chosen BFV specification before the path is admitted. Relinearization follows as a separately checked optimization. `Square` can return three components. OpenFHE's [documented distinction between multiplication without relinearization and relinearization](https://openfhe-development.readthedocs.io/en/latest/api/classlbcrypto_1_1CryptoContextImpl.html) describes that distinction.

BFV multiplication includes scaling and rounding, integer lifts and widened intermediates in addition to coefficient multiplication and reduction modulo `q`. Implement those from the selected specification, and prove their correspondence before connecting the encrypted `Square`.

Specify the selected multiplication as an ordered sequence: the chosen input representatives and lifts, tensor products and intermediate bases, scaling and rounding convention, and final reduction and representation. Derive capacity bounds for each intermediate from the actual algorithm. An implementation that reduces away information before a required scale-and-round step needs a separate equivalence argument. For an RNS implementation, state the basis-extension and reconstruction contracts and whether rounding is exact integer arithmetic or depends on a proved numeric error bound.

The library defines the owned state and ciphertext types used by the callbacks. Platform supplies actual target arithmetic, memory and entropy premises; the library implements the cryptography. Existing library custody and proof contracts govern both the scalar baseline and optimized versions.

## Arithmetic and packed semantics

`src/Arithmetic.clef` defines the source expression and admission guard. Its maximum product is `10000`, maximum answer `10100`, and multiplicative depth one. The encrypted realization covers the accepted `Some` branch. Perform the clear guard on the client before encryption; a worker cannot inspect the hidden input to repeat that branch.

The first profile trusts the client's admission. Peer authentication does not prove an encrypted input lies in range. A hostile-client profile needs a checked range protocol or an explicit result contract over the larger modular domain.

For a batch of `m` admitted values, derive the elementwise map from that same source branch:

```text
slot i contains x[i]                  0 <= i < m <= S
slot i of the decrypted output = x[i] * x[i] + x[i]
remaining slots contain zero padding, which this circuit maps to zero
```

`S` is the selected backend's usable slot count. Slot order and active length are part of the encoding contract. This circuit needs no rotations, slot reductions or bootstrapping. Do not generate rotation keys. Keep different clients or key identities in separate ciphertexts; cross-key packing would require a different cryptographic protocol. After the synchronous scalar runs, pack `[0, 6, 100]`, expecting `[0, 42, 10100]`, then exercise partial and full batches.

For full batching in the common power-of-two cyclotomic construction, check the selected plaintext-ring factorization and root requirements. For the illustrative values, `2N=16384` and `65537 ≡ 1 (mod 16384)`. Check primality and the complete encoding contract as well as that congruence before claiming the available slot count. For a negacyclic NTT over prime RNS limbs using primitive `2N`-th roots, select and validate limbs and roots satisfying the corresponding divisibility, primality and distinctness requirements. Define a level as the selected profile's active modulus basis, and record when that basis changes. These are requirements of the chosen constructions, not universal requirements for every representation.

Parallelism occurs at three levels:

| Scale | Unit | Selection |
| --- | --- | --- |
| Cryptographic SIMD | Many plaintext slots in one ciphertext | Fixed packing map derived from the batch shape |
| Machine SIMD | Polynomial coefficients in RNS limbs | Target-supported integer vector operations implementing admitted modular kernels |
| Service concurrency | Independent ciphertext jobs | Bounded workers and arenas chosen from memory and topology budgets |

Measure the costs at each level. Map plaintext slots and machine SIMD lanes explicitly. A packed operation executes polynomial arithmetic over the full ring.

Use [03: Tier 1-4 proof instrumentation](03-proof-instrumentation.md) for the proof obligations and [06: Implementation and acceptance](06-implementation-and-acceptance.md) for the landing sequence.

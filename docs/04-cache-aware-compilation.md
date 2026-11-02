# Cache-aware compilation

[Documentation index](README.md)

## Joint settlement and compiler ownership

Carry the following participants together in the PSG: source revision and admitted arithmetic branch; lane/slot map and padding; parameter and key requirements; coefficient/NTT form and level at each edge; buffer extents, alignment, aliases and last use; target instruction features, memory spaces and topology; kernel dependencies and completion events. A local change to one participant invalidates the dependent schedule and evidence.

```mermaid
flowchart TD
    A[Admitted arithmetic and batch shape] --> P[Joint PSG settlement]
    B[Cryptographic profile and kernel contracts] --> P
    C[Platform layout, SIMD and topology facts] --> P
    P --> W[Alex witnesses settled portable form]
    W --> R[Backend realizes admitted Clef arithmetic kernels]
    R --> S[Seam preservation or scoped re-dispatch]
    S --> E[Accepted artifact and public resource plan]
    E --> H[Actor admission and placement]
```

Extend the owning CCS/Baker representation and scheduling work, the existing Alex admission mechanism and the selected backend leg. Do not add a semantic FHE dialect, an MLIR plugin or a middle-end pass that rediscovers packing and ownership. An uncertified optimization must re-dispatch affected obligations at the matching seam scope. An unsupported obligation remains unresolved and blocks the dependent commitment.

Keep scalar and optimized Clef realizations of the same circuit plan. The scalar version supplies the arithmetic and proof baseline. The optimized version uses admitted modular arithmetic, NTT and scheduling laws so Baker can settle layout and schedule and the backend can realize target SIMD. Both remain visible Clef implementations under the same verification machinery. A relational result connects their semantics; native acceptance establishes the actual target artifact.

Compare the canonical residues of every ciphertext component and coefficient at a named common representation boundary when both implementations promise coefficient-exact equivalence. Supply identical admitted inputs and, for operations that sample, identical randomness only under an isolated test profile. Decrypted-result agreement remains a separate end-to-end check: a coefficient error can be absorbed by the decryption margin. For two valid realizations with different ciphertext representations or randomness, state the intended semantic relation and its decoding, distribution and noise premises instead of demanding byte equality.

Exercise vector tails only where the actual dimension admits them. The illustrative `N=8192` divides many common vector widths; limb counts, batch sizes, different ring degrees and active packed lengths can still produce tails. Select cases from the actual loop bounds and target widths, including the zero- and partial-tail cases each kernel admits.

## Coefficient layout and working-set model

Recommend a compute view indexed by `[ciphertext component][RNS limb][coefficient]`, with coefficients contiguous in each limb and fixed-width unsigned storage admitted by the kernel. This layout is a candidate for Clef computation. Keep transport serialization and owned computation buffers distinct. Conversion between them has a checked map and measured cost; never reinterpret a serialized ciphertext as an arbitrary coefficient array.

Let `N` be ring degree, `L` the active limb count, `c` the component count and `w` bytes per stored coefficient. The uncompressed coefficient payload is `c * L * N * w`. Headers, alignment, allocator metadata, auxiliary key-switch bases, twiddle tables and scratch are additional. Account for the larger basis and component count during multiplication/key switching as well as the final ciphertext.

For illustration only, `N=8192`, `L=3`, `w=8` gives 384 KiB for a two-component ciphertext and 576 KiB for three components. A later relinearized realization preserving an input alongside a three-component product and a two-component result totals 1344 KiB before evaluation keys and scratch. The initial unrelinearized realization instead reserves its actual three-component answer. These figures describe storage only. Modulus-chain selection and cache residency require separate evidence.

For each candidate schedule, calculate peak live buffers plus the active key/table portion and transport staging. Use full allocation extents and touched cache lines, following the CPU design; useful coefficient bytes alone undercount traffic. Compare that model with target cache capacities, associativity assumptions and competing traffic. Measure cache behavior under the expected competing traffic.

## Recommended kernel patterns

| Kernel or boundary | Recommended pattern | Conditions to preserve |
| --- | --- | --- |
| Coefficient add/multiply | Vectorize contiguous coefficients within one limb; public fixed trip counts; handle tails with admitted masks or a scalar tail | Modular congruence, intermediate width and lazy-reduction bounds, alignment and alias rules |
| NTT/inverse NTT | Stage-aware blocking; retain contiguous butterfly groups and public twiddles; use an explicit permutation or staging buffer for cross-tile stages | Exact root/order convention, coefficient versus transform form, dependency order and scratch bounds; a tile cannot be transformed independently when butterflies cross it |
| Square and relinearize | Reuse the input transform where the backend contract permits; retain the original value for the final add; stream key-switch material in bounded chunks | Component count, extended RNS basis, decomposition, level/form compatibility and last-use boundaries |
| Producer/consumer fusion | Fuse coefficient operations or compatible transform stages only after the joint relation establishes legality | No changed modular overflow behavior, key-switch semantics, ordering or side-channel contract |
| Wire to compute | One bounded decode into an owned compute arena; reuse accepted native storage when layout and ownership already agree | Measured layout/codec, limits before allocation, no hidden copy or stale alias |
| Repeated jobs | Retain read-only context, twiddles and evaluation material; use one exclusive scratch arena per active worker | Bounded public cache, key-set separation, backend thread safety, completion before reuse |

As a starting tile candidate, 256 coefficients across three 64-bit arrays occupy 6 KiB before twiddles and other live state. Enumerate a small target-specific set of legal tile sizes and vector widths at design/build time; include cross-tile traffic, register spills and conversion in the cost. Select from public profile data and retained measurements. Do not hardcode this candidate into source semantics.

Intel's [HEXL paper](https://arxiv.org/abs/2103.16400) identifies NTT and modular multiplication as important vectorization targets. The [HEXL implementation](https://github.com/IntelLabs/hexl) supplies native and AVX-512 paths with CPU-feature dispatch and modulus-dependent arithmetic constraints. Use that published work to inform the first-party Clef kernels; do not infer that an ordinary integer vector multiply implements full modular multiplication safely. For a generated path, discharge the bounds required by each multiply/reduction recipe, including IFMA accumulation where selected.

## Worked fixed-point example: one Barrett limb

The Falcon study asks the compiler to connect a fixed scale, a value range, an intermediate width and an error or exactness claim. A Barrett-style modular multiplication gives HelloFHE an actual integer-kernel example of that pattern. Here fixed-point arithmetic estimates a quotient; the final result is required to be the **exact** modular residue. This is a kernel candidate to prove and implement in Clef, not a claim about the selected BFV multiplication algorithm as a whole.

Choose an integer limb width `ℓ ≥ 2`, a public modulus `q` with `2^(ℓ−1) < q < 2^ℓ`, and operands `0 ≤ a,b < q`. All the following mathematical products and subtractions are exact. Precompute the public reciprocal `μ = floor(2^(2ℓ)/q)` for the selected modulus:

```text
z       = a * b
z_hi    = floor(z / 2^(ℓ−1))
μ       = floor(2^(2ℓ) / q)
p       = z_hi * μ
q_hat   = floor(p / 2^(ℓ+1))
r_prime = z − q_hat * q
r       = r_prime − q*[r_prime ≥ q] − q*[r_prime ≥ 2q]
```

The indicators are mathematical values 0 or 1. Both comparisons refer to the original `r_prime`. The implementation may use another equivalent correction sequence when its own range and lowering obligations are established. A mask-based expression is a candidate for avoiding a secret-dependent branch; inspect the emitted instructions and the target's behavior before claiming constant time.

The reciprocal has binary scale `−2ℓ`: `μ * 2^(−2ℓ)` approximates `1/q` from below. The `z_hi` shift and the final `p` shift are part of the approximation, and their truncation is part of the algorithm. In the notation of a scaled-integer analysis, the first shift discards `ℓ−1` low bits and the second selects the quotient at scale zero. Track those scale changes and the signs of the truncation errors in the PSG along with the actual values and widths.

The central range argument is short enough to use as a candidate domain law. Because `z < q² < 2^(2ℓ)` and `μ ≤ 2^(2ℓ)/q`, the estimate is never greater than `floor(z/q)`. Writing each floor as its exact value minus a fraction smaller than one gives:

```text
z/q − z/2^(2ℓ) − 2^(ℓ−1)/q < p / 2^(ℓ+1) ≤ z/q
```

The two subtracted terms together are less than 2 under the stated bounds. Consequently `floor(z/q)−2 ≤ q_hat ≤ floor(z/q)`, and therefore `0 ≤ r_prime < 3q`. Subtracting `q` for each of the two indicated ranges produces `0 ≤ r < q` and `r ≡ a*b (mod q)`. This argument uses the operand and modulus bounds at the actual multiplication site; changing the input range, reciprocal or shifts requires a new instance.

For a visible toy case, take `ℓ=3`, `q=7`, `a=6`, `b=5`. Then `μ=9`, `z=30`, `z_hi=7`, `p=63`, `q_hat=3`, and `r_prime=9`. The first correction subtracts 7 and the second subtracts 0, yielding `r=2`, the same as `30 mod 7`. This example checks the algebra; it is not a cryptographic parameter set.

### Widths and a lazy-reduction budget

The same proof supplies upper bounds for implementation selection. Under the stated preconditions, `z < 2^(2ℓ)`, `μ < 2^(ℓ+1)`, `z_hi < 2^(ℓ+1)`, `p < 2^(2ℓ+2)`, and `r_prime < 3q`. For `ℓ=62`, the `z` and `p` bounds fit in 124 and 126 unsigned bits respectively, and `r_prime < 3*2^62 < 2^64`. The implementation must still represent the operands of every comparison and correction without wraparound. A compiler cannot assume a native 128-bit operation exists or is constant time on every target; Platform supplies the operation and observation premises for the chosen lowering.

The same range reasoning can license delayed reduction. If an unsigned `W`-bit accumulator begins at zero and adds `k` independent products with `0 ≤ a,b < q`, a sufficient capacity condition is `k*(q−1)² ≤ 2^W−1`. For `q < 2^62` and `W=128`, `k=16` is a conservative candidate. Record the exact starting accumulator, signs, actual operand limits and any additional additions before using this bound in an NTT or polynomial loop. Different kernels may need signed accumulators or different reduction schedules.

The related precision experiment is separate from the kernel law: compare the chosen integer reciprocal and exact correction against independent mathematical division over admitted operands. Exercise values near zero, `q−1`, quotient boundaries and the maximum permitted accumulation. A small exhaustive fixture can explore reduced limb widths; selected full-width vectors and solver obligations exercise the real target widths. Matching a few examples is not a substitute for the all-input quotient and width proof.

### How the obligation travels

The library defines the modular law and the Barrett candidate. CCS/Baker settles the operand bounds, selected `q`, scale changes, widths, comparison meaning and output residue relation for the actual call. The PSG associates those participants with the same obligation. Alex witnesses the settled facts; the backend realizes the selected shifts, multiplications and corrections. The proof path must connect each lowering to the source operation, re-dispatching a suitable width or equivalence obligation at a seam when preservation evidence is unavailable.

Tier 2 can express bounded width and machine-operation checks. Tier 3 supplies the quotient-estimate and modular-congruence law with its instantiated premises. Tier 4 relates admitted scalar and optimized realizations and addresses the stated leakage observer model. These tier assignments describe intended judgments; the actual checker and supported theory must be recorded for each commitment. Runtime timing and cache measurements remain measurements associated with the artifact and target, and help investigate the assumptions of a timing model.

Obtain vector features and OS support from the selected platform/CPU contract. Generate or select an admitted scalar fallback when the deployment policy permits it; an explicitly required feature fails admission when absent. Measure AVX2/AVX-512 candidates where supported, accounting for frequency and bandwidth effects. Wider vectors do not establish a speedup.

## Placement, concurrency and GPU realization

Start with one worker and a fixed backend thread budget. Increase workers only within a measured byte budget. Choose either multiple mostly single-threaded evaluators or a smaller number of internally parallel evaluators; bound their product against the CPU allocation to avoid nested oversubscription.

Prospero's placement policy should prefer a stable cache/NUMA domain for a session's public material when that reduces total cost. Account for queue delay and load balance before pinning. Use first-touch or supported placement to locate the arena's physical pages under that policy. Align and round mutable worker metadata, queue endpoints and counters using the actual sharing granularity. Never change the declared transport layout silently.

For GPU execution, retain coefficient-contiguous access across neighboring lanes, stage only butterflies whose reuse repays LDS/shared-memory and barrier cost, and make cross-workgroup dependencies separate launches or another admitted synchronization mechanism. Batch enough independent ciphertext work to amortize launch and transfers. Keep host and device buffers live until the recorded completion event, then publish the reply. Check these obligations through the GPU host-dispatch and completion contracts. Use CPU execution for the initial latency baseline, then compare device end-to-end cost for larger batches.

## Side-channel and optimization contract

The worker follows a schedule determined by public circuit, context, shape and deployment profile. Do not skip encrypted zero lanes, choose secret-dependent addresses, or tune from decrypted results. Batch length, queue timing and context identity are public metadata in the first profile; hiding them requires fixed-size padding and a separately stated traffic/scheduling contract.

A fixed circuit does not establish side-channel resilience of key generation, encryption, decryption, modular reduction or memory handling. Inspect backend contracts and lowered code for the selected observer model. Secret-side clearing must survive optimization and cover copies and library allocations. Dispatch among public CPU capabilities is compatible with this design; secret-dependent dispatch is not. Hold cryptographic parameters fixed during cache experiments.

The Falcon fixed-point study motivates range-licensed arithmetic transformations across cryptographic workloads. For an FHE lazy-reduction schedule, derive the permitted number and order of unreduced operations from the actual operand bounds and intermediate widths, then retain that relation through vectorization and lowering. If a fixed-point approximation is selected for a particular kernel, its scale and numeric-error bound join the same schedule and layout participants. Check constant-time behavior against the declared target model after lowering. Public tile selection and a fixed loop count are useful premises, but neither alone establishes the whole leakage claim.

Tier 2 supplies local range, width, alignment and resource premises. Tier 3 can supply registered kernel and service lemmas. Tier 4 relates realizations, traces or distributions, including computational RHL/pRHL confidentiality and leakage judgments under named assumptions. Security is one use of its broader relational remit. Profile counters support measured performance claims; they do not discharge a leakage theorem.

The local [OpenFHE HEXL study](08-openfhe-study-and-attribution.md#hexl-modular-arithmetic-and-transforms) pins the arithmetic and transform excerpts that inform this plan. Its lessons become contracts and original Clef kernels under the existing proof owners.

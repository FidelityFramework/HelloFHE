# HelloFHE

HelloFHE is a Clef project for evaluating `x * x + x` on encrypted integers. The client encrypts the input and decrypts the result. Input `6` produces `42`.

The cryptographic implementation resides in first-party Pure-NTU Clef within [Fidelity.Cryptography](https://forge.spkez.dev/FidelityFramework/Fidelity.Cryptography). HelloFHE exercises Tier 1-4 proof instrumentation in the Clef ProofKernel, PSG hypergraph, and MLIR/SMT lowering; acceptance requires evidence for the computation and its lowering under Bozzetto leases.

## Source

The source defines the checked clear reference, the synchronous first-party BFV provider (`N=8192, t=65537` 4-limb BEHZ RNS and `N=256` scalar baseline), and the Tier 1-4 validation dossier.

| File | Responsibility |
| --- | --- |
| [src/Arithmetic.clef](src/Arithmetic.clef) | Input admission (`0..100`), Tier 2 bounds, and shared square/add sequence |
| [src/Protocol.clef](src/Protocol.clef) | Local client/evaluator call surfaces (`FHE-ADL-S03`) and message boundary shapes |
| [src/Experiment.clef](src/Experiment.clef) | Synchronous encrypted flow and resource retirement |
| [src/BfvProvider.clef](src/BfvProvider.clef) | First-party `Fidelity.Cryptography.Fhe` BFV provider (admitted `N=8192` BEHZ RNS + `N=256` scalar) |
| [src/PackedBatch.clef](src/PackedBatch.clef) | Increment 4-5 packed SIMD batching (`[0,6,100]`, `1/3/S-1/S/S+1`), relinearization, and L1-tiled NTT benchmarks |
| [src/Program.clef](src/Program.clef) | Checked CLI entry point (`--check-boundaries`, `--eval <int>`, `--fhe-sync`, `--fhe-faults`, `--fhe-packed`, `--bench`, default `6 -> 42`) |
| [HelloFHE.fidproj](HelloFHE.fidproj) | Executable project manifest and ordered source files |
| [proofs/rocq/HelloFheBfv.v](proofs/rocq/HelloFheBfv.v) | Zero-axiom Rocq 9.3.0 proof auditor (bounds, degree-2 BFV algebra, lifecycle conservation) |
| [proofs/dossiers/hellofhe-bfv-dossier.md](proofs/dossiers/hellofhe-bfv-dossier.md) | Reconciled Substantiation Dossier (`Open`, `Falsified`, `Checks`, `Guarantees`, `RestsOn`, `CORRESPONDENCE`) |
| [tests/HelloFHE.Validation](tests/HelloFHE.Validation/HelloFHE.Validation.fsproj) | Typed `.NET` validation harness run under Bozzetto leases |

The admitted clear input range is `0..100`, with results in `0..10100`.

## Documentation (Forgejo Wiki)

All project design documents and architectural rulings live in the [HelloFHE Wiki](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki):

- [Home](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Home)
- [Architectural Decision Ledger](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Architectural-Decision-Ledger)
- [Overview and Foundations](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Overview-and-Foundations)
- [First Party Cryptography](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/First-Party-Cryptography)
- [Tier 1 to 4 Proof Instrumentation](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Tier-1-to-4-Proof-Instrumentation)
- [Cache Aware Compilation](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Cache-Aware-Compilation)
- [Actor Lifecycle and Storage](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Actor-Lifecycle-and-Storage)
- [Implementation and Acceptance](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Implementation-and-Acceptance)
- [Sources Provenance and OpenFHE Study](https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki/Sources-Provenance-and-OpenFHE-Study)

## Working with Composer and Bozzetto

`HelloFHE.fidproj` targets a 64-bit native executable (`[platform] word_size = 64`) linked against sibling `Fidelity.Cryptography.Fhe`. Source order is arithmetic, protocol, experiment, BFV provider, entry point.

Run builds (`clef compile HelloFHE.fidproj`) and `.NET` validation suites (`dotnet run --project tests/HelloFHE.Validation`) in this primary checkout under a Bozzetto lease. Keep scratch fixtures, logs, and generated artifacts under ignored `build/`.

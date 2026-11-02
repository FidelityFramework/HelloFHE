# Actor lifecycle and ciphertext storage

[Documentation index](README.md)

Service hosting, bounded admission, terminal outcomes, Firecracker and Worker deployment, and MBS persistence.

Olivier defines evaluator behavior, Prospero provides bounded supervision and placement, and Ariel handles execution and transport. Use their contracts with the selected native substrate.

The service state contains a validated public context, required evaluation material, circuit/artifact identity, bounded admission accounting and worker availability. Client key state remains in the client process. Each active evaluator owns its arena; read-only public tables may be shared only under the backend's concurrency contract.

One actor job contains one ciphertext batch. Batch on the client under one key and encoding; the worker schedules those jobs without decrypting or repacking their hidden slots. Initial scheduling is FIFO within a session and bounded fair selection across sessions. Coexponential completion uses a finite admitted batch, fair scheduling and total correctness of the whole continuation, including native completion and reply handling. Do not let a worker retain an arena while synchronously waiting for another evaluator; callbacks re-enter through the owned completion path.

## Envelope and admission

Extend `src/Protocol.clef` when connecting transport; it currently records only invocation and payload. The binding must carry or resolve the following fields without treating them as proof tags inside the ciphertext:

| Public field | Admission rule |
| --- | --- |
| Protocol/codec version | Select one supported bounded decoding contract |
| Session epoch and key-set/context identity | Resolve an already admitted context; reject stale or cross-context messages |
| Circuit/artifact and parameter-profile identity | Match the accepted source realization and resource plan |
| Invocation identity and request digest | Match one pending completion; reject identity reuse with different request content |
| Active lane count and payload extent | Fit the packing plan and byte limits; bound expanded decode size too |
| Outcome and optional public error class | Exactly one local terminal selection; no plaintext or secret-bearing diagnostics |

Use authenticated transport or authenticated framing to bind these fields and the ciphertext to the intended peer. Authenticate the sender and bind each message to the selected computation and invocation. The artifact identity selects that computation.

Specify separately how the client authenticates the edge endpoint, how the edge authenticates to lab ingress and how the client authenticates the reply. Choose end-to-end framing when the edge is outside the integrity trust boundary; if the edge terminates and reissues authenticated messages, record the edge as trusted for integrity. Bind reply authentication to the invocation, context and circuit before client decryption. The client's local result, comparison and decryption-dependent diagnostics must not become an unintended feedback channel to the evaluator; define visible retries and timing in the deployment's observation model.

Evaluate a post-quantum signature for the authenticated envelope as a distinct protocol choice. A Falcon/FN-DSA-family signature may authenticate its signed fields under the selected specification and key-management assumptions. It does not encrypt the envelope, validate the hidden plaintext range or prove that the evaluator executed the circuit. Keep signing keys separate from FHE secret keys, and define replay protection, canonical signed bytes, authorization and key rotation. Bind the signed fields to the same context, circuit, invocation and ciphertext digest used by admission. Track the selected specification and compatibility separately from the fixed-point Falcon research.

### A concrete end-to-end authentication contract

The following is the initial protocol shape to evaluate. It leaves the signature and digest algorithms to an admitted profile and keeps their keys separate from both the FHE secret and transport credentials.

```text
request body:
  protocol domain | codec version | client identity and key epoch
  | invocation and attempt | session and FHE context identity
  | circuit and parameter profile identity | client nonce
  | ciphertext length | digest(ciphertext)

request authentication = Sign_client(canonical(request body))

reply body:
  reply domain | codec version | evaluator identity and key epoch
  | invocation and attempt | digest(canonical request body)
  | public outcome class | result length | digest(result ciphertext)

reply authentication = Sign_evaluator(canonical(reply body))
```

The domains distinguish request and reply signatures from every other use of the keys. Define the canonical byte order, field encoding, hash, signature profile and handling of optional fields before either endpoint signs. An authenticated key identifier resolves through the recipient's authorized key set; an untrusted header alone does not grant authority. The request digest binds a reply to the exact request rather than only to a reusable invocation number.

Client authentication, transport authentication and evaluator authentication are different checks. HTTPS authenticates the endpoint according to its configured trust and protects its transport hop. If the Cloudflare Worker terminates that connection, it can observe the bytes delivered there. The Worker may forward an end-to-end signed envelope without having authority to change its authenticated contents. The lab ingress separately authenticates the Worker or another admitted peer. If the deployment delegates envelope integrity to the Worker instead, record that Worker as trusted for integrity and identify both hops explicitly.

Bound ciphertext and envelope sizes before expensive processing. The receiver validates the envelope structure and digest and verifies the signature under the selected admission policy before accepting the enclosed context and ciphertext for evaluation. Digest calculation itself must remain bounded. The actor credit system reserves the admitted work and expanded memory before deserialization and evaluation. A replay ledger, keyed by authenticated sender, epoch and invocation/attempt, states its retention and restart behavior. The client accepts a reply only for an outstanding request and applies its own duplicate policy. An authorized sender can still submit expensive or invalid work, so authentication is not a replacement for resource admission.

Signature validity establishes origin and integrity under the chosen signature and key-management assumptions. It does not establish that a ciphertext decrypts correctly or that the evaluator used the promised artifact. The operator's deployment record relates image, executable, platform and proof-evidence identities. A stronger remote-execution claim requires a separately specified mechanism and verifier.

### Decryption reactions and the observer

The client may display the decrypted value and local comparison to its trusted operator. Define which outputs, errors, retries, timestamps and follow-on requests are visible to the Cloudflare Worker, lab ingress and evaluator. In particular, an authenticated evaluator can still be a source of malicious replies under a threat model where that evaluator is untrusted. Authentication of origin does not rule out a reaction attack by the authenticated party.

Treat decryption and the result comparison as client-owned operations. Define remote retry and failure behavior from the public transport and protocol state, and analyze any observable differences that depend on the decrypted value. Separate visible transport failure from private decode, mismatch and diagnostic details where the selected protocol requires it. A new FHE key for each invocation can limit some forms of cross-invocation reuse, but it does not by itself eliminate leakage about an individual input or prevent multiple observations within an invocation. Choose key lifetime and request limits together with the observer model.

Use a deliberately insecure, test-owned key and a client configured to leak a comparison result to construct a reaction-channel negative control. Compare it with the intended protocol by recording the logical messages, outcomes and retry decisions visible to the test observer. Encrypted transport, randomized signatures and network scheduling mean literal packet-byte equality is not generally the right invariant. Timing measurements can reveal differences on the measured configurations; a broader timing claim needs the specified target and leakage argument. No production client is configured as a decryption oracle for this test.

Before deserialization, reserve the admitted worst-case expanded job bytes, scratch and result capacity as well as a job slot. Cap context/key installation separately. When credits are exhausted, return a bounded busy outcome or apply transport backpressure before accepting more payload. Do not use an unbounded mailbox or a diagnostic pending-count value as the admission mechanism.

## State transitions

| Current state and event | Action | Resource and reply rule |
| --- | --- | --- |
| Unadmitted, invalid framing/context | Reject before evaluation | Release bounded transport staging; no evaluator arena acquired |
| Admitted, queued | Record epoch, invocation and request identity | Hold accounted bytes and one pending reply authority |
| Queued, worker available | Transfer request ownership and launch | Worker owns input, scratch and output reservation |
| Running, native/device completion | Validate completion identity and construct result or failure | Select terminal outcome once; arena remains live through every native reference |
| Terminal selected, transport publish | Send or record bounded delivery failure | Release payload after transport consumption; release credits at actual last use |
| Queued, cancellation | Remove queued job atomically | Select cancelled once and retire its reservation |
| Running, cancellation/timeout | Record request to cancel; stop only at a supported safe boundary | Local timeout does not free live native buffers; eventual completion is consumed or discarded through the same terminal gate |
| Draining, stop | Refuse new admission and finish/cancel owned work | Retire arenas and public context only after completions have settled |
| Restart or crashed session | Advance epoch; resolve outstanding attempts as unknown/failed according to the binding | Reject stale completions; reclaim only through process termination or confirmed native completion |

At-most-once local terminal selection does not imply exactly-once remote execution or reply delivery. Keep a bounded completion ledger until the admitted acknowledgment/retention boundary. Retrying after an ambiguous crash creates a fresh attempt identity; do not promise deduplication after ledger expiry. Late replies cannot consume a new attempt's authority.

Immediate disposal follows the justified last use, including native callbacks and transport consumption. Active marshaling makes that ownership transfer explicit. Zero-copy is selected only when the accepted representation, aliasing and lifetime contracts permit it; a copy can improve locality and simplify retirement.

## Firecracker and Worker deployment

Deploy the evaluator as a Clef unikernel in a Firecracker microVM in the lab. Keep the client and its secret key outside the evaluator. The client constructs and validates the public context and required evaluation material, encrypts an admitted integer, sends its ciphertext, and decrypts the returned ciphertext. The evaluator applies the existing `Arithmetic.polynomial` circuit, `x * x + x`, using the first-party encrypted square and add operations. For input 6, the client checks that the decrypted result is 42. The Worker routes the request and response without needing the secret key or plaintext.

```text
Client: validate and encrypt 6
    → Worker: authenticate and route ciphertext
        → lab ingress: forward bounded request
            → Firecracker guest: admit context and evaluate x*x+x
        ← ciphertext result
    ← ciphertext result
Client: decrypt and check 42
```

Use an authenticated HTTPS endpoint for Worker-to-lab ingress. Define how the lab endpoint is reached, authenticated and exposed before deploying the Worker. The Worker preserves the invocation, context, circuit and codec identities and applies request and response byte limits. It does not decode or log secret or plaintext values. Use the same BAREWire envelope and admission rules in this document for the evaluator boundary; if the Worker forwards opaque bytes, validate the framing at the first trusted endpoint that interprets it.

The client validates the stated clear input range `0..100` before encryption. The evaluator cannot establish that hidden input is in range by inspecting a ciphertext. A deployment that needs server-enforced range admission must define separate evidence for that statement; otherwise it treats client range admission as a precondition. Select an exact-integer cryptographic profile with plaintext capacity and a justified noise budget for the square and addition. Bind the profile, key-set, circuit and serialized ciphertext to the authenticated invocation. Generate secret keys with the required entropy on the client and keep them and intermediate plaintext out of the guest, Worker, logs and captured traffic. Public context and evaluation material may be supplied to the evaluator according to their own size, lifetime and authenticity contracts.

The lab Firecracker profile defines guest boot, console, timer, memory and network devices, image and platform identities, request readiness, shutdown and resource limits. Record whether the selected virtual devices use MMIO or another transport from the actual guest and Firecracker configuration. Integrate these services through the owning platform and Clef runtime contracts. Route network I/O and evaluation through bounded actors, and dispatch completion through the terminal-selection and arena-lifetime rules above.

Select and record the Platform profile that actually builds the guest artifact. A hosted Linux guest and a directly booted Clef unikernel are distinct lab profiles, each with its own kernel or boot contract, network and device support, and measured image. Link the circuit identity to the client and guest builds, and record guest image, platform, executable and proof-evidence identities together. That deployment record ties the operator's chosen artifacts to the evidence; a claimed artifact identity in a request alone does not remotely attest what executed.

Cloudflare's [container architecture](https://developers.cloudflare.com/containers/concepts/architecture/) describes a Linux container running inside a Cloudflare-managed Firecracker microVM. Preserve the separate lab guest and Cloudflare container profiles. An experiment targeting Cloudflare Containers must establish how the selected Clef artifact satisfies its Linux entry-point, networking and lifecycle contract. Keep the circuit and authenticated ciphertext protocol shared across both profiles. A Worker that calls the lab guest directly exercises Worker-to-lab routing; it does not establish that the guest image runs as a Cloudflare Container.

FHE protects the plaintext during evaluation under the admitted cryptographic assumptions. It does not by itself authenticate a request, prove that the evaluator ran the intended circuit, hide all traffic metadata or guarantee a response. Bind correctness evidence to the admitted circuit and artifact using the proof workflow in [03](03-proof-instrumentation.md), and report transport, resource and cryptographic observations under their own contracts.

## Ciphertext persistence with MBS

Use MBS as ciphertext storage, keyed by context/key-set, circuit/profile identity, codec version and ciphertext digest. Recovery validates those identities before loading an object for evaluation. Keep secret keys and plaintext staging out of the worker store. Bound the in-memory working set and account for fetch/decode cost when scheduling.

Define an atomic commit and replay policy for durable job/result records and retry handling. Separate dropping a cache reference, retiring a blob and erasing a client secret. Worker restart must preserve the client custody boundary and reject objects from an incompatible context.

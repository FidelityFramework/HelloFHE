module HelloFHE.Validation.Program

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open FSharp.Data.Rocq.Structure
open FSharp.Data.Rocq.Project

type ProcessOutput = {
    ExitCode: int
    StdOut: string
    StdErr: string
    TimedOut: bool
}

type CompilerOpenEntry = {
    Kind: string
    FunctionName: string
    Abi: string option
    CoveredSites: int option
    RestsOn: string list
}

type CompilerProofSummary = {
    AdmissionVerdict: string
    CallableInterfaceDigest: string
    ObligationsTotal: int
    ObligationsStatic: int
    ObligationsPending: int
    ContractsTotal: int
    ContractsProved: int
    ContractsT2: int
    ContractsT4: int
    ContractsRefuted: int
    ContractsUnsettled: int
    OpenEntries: CompilerOpenEntry list
}

type SourceProofReceipt = {
    FidelityCryptographyHeadSha: string
    ArithmeticClefSha256: string
    ExperimentClefSha256: string
    BfvProviderClefSha256: string
    PackedBatchClefSha256: string
    ProgramClefSha256: string
    CallableInterfaceDigest: string
    MlirSha256: string
    ElfBinarySha256: string
    RocqSourceSha256: string
    RocqSourceMd5: string
    RocqGlobMd5: string
}

let private runProcess (fileName: string) (workingDir: string) (args: string list) (timeoutMs: int) (stdinText: string option) : Result<ProcessOutput, string> =
    let psi = ProcessStartInfo()
    psi.FileName <- fileName
    psi.WorkingDirectory <- workingDir
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.RedirectStandardInput <- stdinText.IsSome
    psi.UseShellExecute <- false
    psi.CreateNoWindow <- true
    for a in args do
        psi.ArgumentList.Add(a)
    try
        match Process.Start(psi) with
        | null -> Error $"Failed to start '{fileName}'."
        | proc ->
            use proc = proc
            match stdinText with
            | Some txt ->
                proc.StandardInput.Write(txt)
                proc.StandardInput.Close()
            | None -> ()
            let outTask = proc.StandardOutput.ReadToEndAsync()
            let errTask = proc.StandardError.ReadToEndAsync()
            if not (proc.WaitForExit(timeoutMs)) then
                try proc.Kill(true) with _ -> ()
                Ok { ExitCode = -1; StdOut = ""; StdErr = $"Timed out after {timeoutMs} ms."; TimedOut = true }
            else
                Ok { ExitCode = proc.ExitCode; StdOut = outTask.Result; StdErr = errTask.Result; TimedOut = false }
    with ex ->
        Error $"Exception running '{fileName}': {ex.Message}"

let private sha256File (path: string) : string =
    use stream = File.OpenRead(path)
    Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()

let private resolveExecutable (name: string) (fallbacks: string list) : string option =
    let pathDirs =
        match Option.ofObj (Environment.GetEnvironmentVariable("PATH")) with
        | None -> []
        | Some p when String.IsNullOrWhiteSpace(p) -> []
        | Some p -> p.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) |> Array.toList
    let candidates = (pathDirs |> List.map (fun d -> Path.Combine(d, name))) @ fallbacks
    candidates |> List.tryFind File.Exists

let private findRepoRoot () : string =
    let rec walk (dirOpt: DirectoryInfo option) =
        match dirOpt with
        | None -> failwith "Could not locate HelloFHE.fidproj in parent directories."
        | Some d ->
            if File.Exists(Path.Combine(d.FullName, "HelloFHE.fidproj")) then d.FullName
            else walk (Option.ofObj d.Parent)
    walk (Some (DirectoryInfo(Directory.GetCurrentDirectory())))

let private reconcileCommittedDossierFiles
    (committedJsonPath: string)
    (committedMdPath: string)
    (expectedJsonText: string)
    (expectedMdText: string) : Result<unit, string> =
    if not (File.Exists(committedJsonPath)) then
        Error $"Committed dossier JSON missing at '{committedJsonPath}' (pass --rebind-dossier only when intentionally updating dossier)."
    elif not (File.Exists(committedMdPath)) then
        Error $"Committed dossier Markdown missing at '{committedMdPath}' (pass --rebind-dossier only when intentionally updating dossier)."
    else
        let actualJson = File.ReadAllText(committedJsonPath)
        let actualMd = File.ReadAllText(committedMdPath)
        let errs = ResizeArray<string>()
        if not (String.Equals(actualJson, expectedJsonText, StringComparison.Ordinal)) then
            errs.Add($"Committed dossier JSON '{committedJsonPath}' differs from freshly generated dossier (tamper or stale artifact).")
        if not (String.Equals(actualMd, expectedMdText, StringComparison.Ordinal)) then
            errs.Add($"Committed dossier Markdown '{committedMdPath}' differs from freshly generated dossier (tamper or stale artifact).")
        if errs.Count > 0 then Error (String.Join(" | ", errs))
        else Ok ()

let private checkBoundaryOutputs (binaryPath: string) (workDir: string) : Result<string list, string> =
    let errors = ResizeArray<string>()
    let lines = ResizeArray<string>()
    match runProcess binaryPath workDir [ "--check-boundaries" ] 30_000 None with
    | Error err -> errors.Add(err)
    | Ok r when r.TimedOut -> errors.Add("--check-boundaries timed out.")
    | Ok r ->
        let outLines =
            r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.map (fun s -> s.Trim())
        let expected = [|
            "BOUNDARY:0=Some(0)"
            "BOUNDARY:6=Some(42)"
            "BOUNDARY:100=Some(10100)"
            "BOUNDARY:-1=None"
            "BOUNDARY:101=None"
        |]
        if r.ExitCode <> 0 || outLines <> expected then
            let got = String.Join("; ", outLines)
            errors.Add($"--check-boundaries mismatch (exit={r.ExitCode}): got [{got}]")
        else
            lines.Add("--check-boundaries: 5/5 exact")

    let evalCases = [
        ("0", 0, "RESULT:Some(0)")
        ("6", 0, "RESULT:Some(42)")
        ("100", 0, "RESULT:Some(10100)")
        ("-1", 2, "RESULT:None")
        ("101", 2, "RESULT:None")
        ("abc", 2, "RESULT:Malformed")
    ]
    for (arg, expExit, expOut) in evalCases do
        match runProcess binaryPath workDir [ "--eval"; arg ] 30_000 None with
        | Error err -> errors.Add($"--eval {arg}: {err}")
        | Ok r when r.TimedOut -> errors.Add($"--eval {arg} timed out.")
        | Ok r ->
            let actual = r.StdOut.Trim()
            if r.ExitCode <> expExit || actual <> expOut then
                errors.Add($"--eval {arg} mismatch: exit={r.ExitCode} (exp {expExit}), out='{actual}' (exp '{expOut}')")
            else
                lines.Add($"--eval {arg} -> {actual} (exit {r.ExitCode})")

    if errors.Count > 0 then Error (String.Join(" | ", errors))
    else Ok (Seq.toList lines)

let private copyHelloFheProjectForMutation (repoRoot: string) (dstDir: string) : unit =
    Directory.CreateDirectory(Path.Combine(dstDir, "src")) |> ignore
    let cryptoAbs = Path.GetFullPath(Path.Combine(repoRoot, "../Fidelity.Cryptography"))
    let origFidproj = File.ReadAllText(Path.Combine(repoRoot, "HelloFHE.fidproj"))
    let rewritten = origFidproj.Replace("../Fidelity.Cryptography", cryptoAbs, StringComparison.Ordinal)
    File.WriteAllText(Path.Combine(dstDir, "HelloFHE.fidproj"), rewritten)
    for rel in [ "src/Arithmetic.clef"; "src/Protocol.clef"; "src/Experiment.clef"; "src/BfvProvider.clef"; "src/PackedBatch.clef"; "src/Program.clef" ] do
        File.Copy(Path.Combine(repoRoot, rel), Path.Combine(dstDir, rel), true)

let private renderDossierTexts
    (receipt: SourceProofReceipt)
    (clefVersion: string)
    (elfTargetLine: string)
    (clefSummary: CompilerProofSummary)
    (rocqTheorems: string list)
    (falsifiedRecords: (string * string * string) list)
    (boundaryFixtureCount: int)
    (syncLineCount: int)
    (faultLineCount: int)
    (packedCheckCount: int)
    (benchOpsCount: int) : string * string =
    let condBoundsEntries = clefSummary.OpenEntries |> List.filter (fun e -> e.Kind = "conditional_bounds")
    let externFfiEntries = clefSummary.OpenEntries |> List.filter (fun e -> e.Kind = "extern_ffi")
    let condFnList =
        condBoundsEntries
        |> List.map (fun e -> e.FunctionName)
        |> List.distinct
        |> fun xs -> String.Join(", ", xs)
    let namedExternFns =
        externFfiEntries
        |> List.map (fun e -> e.FunctionName)
        |> List.filter (fun n -> n <> "<anon>")
        |> List.distinct
        |> fun xs -> String.Join(", ", xs)
    let externAbis =
        externFfiEntries
        |> List.choose (fun e -> e.Abi)
        |> List.distinct
        |> fun xs -> if List.isEmpty xs then "none" else String.Join(",", xs)
    let externRestsOn =
        externFfiEntries
        |> List.collect (fun e -> e.RestsOn)
        |> List.distinct
        |> fun xs -> if List.isEmpty xs then "none" else String.Join(",", xs)
    let proofKernelSummary =
        $"verdict={clefSummary.AdmissionVerdict}: {clefSummary.ContractsProved}/{clefSummary.ContractsTotal} declared contracts proved (T2={clefSummary.ContractsT2}, T4={clefSummary.ContractsT4}, refuted={clefSummary.ContractsRefuted}, unsettled={clefSummary.ContractsUnsettled}); {clefSummary.ObligationsStatic}/{clefSummary.ObligationsTotal} obligations static ({clefSummary.ObligationsPending} pending); compiler open[]={clefSummary.OpenEntries.Length} ({condBoundsEntries.Length} conditional_bounds: [{condFnList}]; {externFfiEntries.Length} extern_ffi abi=[{externAbis}] restsOn=[{externRestsOn}] incl. [{namedExternFns}] + anon closures, tracked in clef#234)."

    let openItems = [
        ("OPEN-COMPILER-DOSSIER-ENTRIES",
         $"Measured clef.dossier.v1 open[] contains {clefSummary.OpenEntries.Length} entries ({condBoundsEntries.Length} conditional_bounds on [{condFnList}]; {externFfiEntries.Length} extern_ffi entries with abi=[{externAbis}] / restsOn=[{externRestsOn}] on HelloFHE closures [{namedExternFns}] and anonymous lambdas, tracked as compiler emitter defect clef#234) and {clefSummary.ObligationsPending}/{clefSummary.ObligationsTotal} pending obligations.")
        ("OPEN-BFV-NOISE-BOUND-ROCQ",
         "HelloFheBfv.v proves the unrelinearized 2->3 Square + padded Add algebraic expansion and decode margin over scalar Z (not polynomial ring Z[X]/(X^N+1)), and bfv_unrelin_decode_under_margin takes the reduced phase congruence hypothesis separately from bfv_unrelin_phase_expansion_exact. Worst-case depth-1 noise margin over Z[X]/(X^N+1) for N=8192 is verified via Fidelity.Cryptography BfvScale.evaluateDepth1Profile + BigInteger differential oracle (#65).")
        ("OPEN-EXPERIMENT-LIFECYCLE-ROCQ",
         "Stage-failure cleanup and resource conservation of Experiment.run are verified by live runtime fault injection (--fhe-faults across stages 1..7 + N=8192 Add fault + OOB) and real-source mutation MUT-2-CLEANUP-LEAK; formal Clef-to-Rocq control-flow extraction remains open.")
        ("OPEN-CLUTCH-PRHL-BFV",
         "Probabilistic Ring-LWE IND-CPA / noise-tail coupling proofs target Clutch/Approxis per CRYPTO-ADL-10 (not yet pinned in TOOLCHAIN-MANIFEST).")
    ]

    let restsOnItems = [
        "Ring-LWE hardness for N=8192, Q=120-bit 4-limb BEHZ RNS (L=120 <= 214, Bossuat et al. CIC 1(4):26 / IACR 2024/463 Table 5.2 classical 128-bit, ternary secret, sigma=3.19)."
        "Fidelity.Cryptography first-party BFV scalar & RNS BigInteger differential and ELF constant-time decrypt gates (Fidelity.Cryptography#24, #25, #65)."
        "Deterministic test-seed isolation (*Internal entrypoints used for synchronous test harness; production custody uses *WithRandom per CRYPTO-ADL-04)."
        "Target x86-64 constant-time instruction execution contract for masked CT decrypt."
    ]

    let correspondenceItems = [
        ("HelloFHE.Arithmetic.calculate / calculateAdmitted",
         "Clef ProofKernel require/ensure/prove [0,100]->[0,10100] + real-source mutations MUT-1A/MUT-1B (CCS8483)",
         "arithmetic_admitted_bounds, arithmetic_fixtures_exact, bfv_hello_fhe_t65537_admits_all_outputs")
        ("Fidelity.Cryptography.Fhe.BfvEval / BfvNttRnsEval unrelinearized 2->3 Square + padded Add + CT 3-comp Decrypt",
         "Synchronous 0->0, 6->42, 100->10100 (N=8192 BEHZ RNS & N=256 scalar, PK & SK modes) with non-identity ciphertext witness",
         "Scalar-Z algebraic lemmas: bfv_decode_margin_exact, bfv_unrelin_square_add_phase_identity, bfv_unrelin_phase_expansion_exact, bfv_unrelin_decode_under_margin (polynomial-ring noise bound in OPEN-BFV-NOISE-BOUND-ROCQ)")
        ("HelloFHE.Experiment.run / HelloFHE.BfvProvider stage-failure resource retirement",
         "Executed runtime fault controls (--fhe-faults: stages 1..7 incl. exit 8 mismatch, N=8192 Add fault, OOB) + real-source mutation MUT-2-CLEANUP-LEAK",
         "None (runtime + mutation verified; formal Clef-to-Rocq extraction in OPEN-EXPERIMENT-LIFECYCLE-ROCQ; compiler extern_ffi closure entries in OPEN-COMPILER-DOSSIER-ENTRIES)")
    ]

    let options = JsonWriterOptions(Indented = true)
    use ms = new MemoryStream()
    use w = new Utf8JsonWriter(ms, options)
    w.WriteStartObject()
    w.WriteString("schema", "hellofhe.substantiation-dossier.v1")
    w.WriteString("project", "HelloFHE")
    w.WriteString("compiler", clefVersion)
    w.WriteString("targetElf", elfTargetLine)

    w.WriteStartArray("open")
    for (id, desc) in openItems do
        w.WriteStartObject()
        w.WriteString("id", id)
        w.WriteString("description", desc)
        w.WriteEndObject()
    w.WriteEndArray()

    w.WriteStartArray("compilerOpenEntries")
    for e in clefSummary.OpenEntries do
        w.WriteStartObject()
        w.WriteString("kind", e.Kind)
        w.WriteString("function", e.FunctionName)
        match e.Abi with Some a -> w.WriteString("abi", a) | None -> ()
        match e.CoveredSites with Some c -> w.WriteNumber("coveredSites", c) | None -> ()
        w.WriteStartArray("restsOn")
        for r in e.RestsOn do
            w.WriteStringValue(r)
        w.WriteEndArray()
        w.WriteEndObject()
    w.WriteEndArray()

    w.WriteStartArray("falsified")
    for (id, kind, observed) in falsifiedRecords do
        w.WriteStartObject()
        w.WriteString("id", id)
        w.WriteString("kind", kind)
        w.WriteString("observed", observed)
        w.WriteEndObject()
    w.WriteEndArray()

    w.WriteStartObject("checks")
    w.WriteNumber("increment1BoundaryFixtures", boundaryFixtureCount)
    w.WriteNumber("increment3SyncBfvRuns", syncLineCount)
    w.WriteNumber("increment3StageFaultControls", faultLineCount)
    w.WriteNumber("increment45PackedChecks", packedCheckCount)
    w.WriteNumber("increment45BenchOpsVerified", benchOpsCount)
    w.WriteString("clefAdmissionVerdict", clefSummary.AdmissionVerdict)
    w.WriteNumber("clefObligationsTotal", clefSummary.ObligationsTotal)
    w.WriteNumber("clefObligationsStatic", clefSummary.ObligationsStatic)
    w.WriteNumber("clefObligationsPending", clefSummary.ObligationsPending)
    w.WriteNumber("clefContractsTotal", clefSummary.ContractsTotal)
    w.WriteNumber("clefContractsProved", clefSummary.ContractsProved)
    w.WriteNumber("clefContractsT2", clefSummary.ContractsT2)
    w.WriteNumber("clefContractsT4", clefSummary.ContractsT4)
    w.WriteNumber("clefContractsRefuted", clefSummary.ContractsRefuted)
    w.WriteNumber("clefContractsUnsettled", clefSummary.ContractsUnsettled)
    w.WriteNumber("clefOpenEntryCount", clefSummary.OpenEntries.Length)
    w.WriteEndObject()

    w.WriteStartObject("guarantees")
    w.WriteString("tier1And2ClefProofKernel", proofKernelSummary)
    w.WriteStartArray("tier3And4RocqTheorems")
    for thm in rocqTheorems do
        w.WriteStringValue(thm)
    w.WriteEndArray()
    w.WriteString("rocqAxioms", "Closed under the global context (0 axioms, 0 Admitted, rocqchk -norec passed)")
    w.WriteEndObject()

    w.WriteStartArray("restsOn")
    for r in restsOnItems do
        w.WriteStringValue(r)
    w.WriteEndArray()

    w.WriteStartArray("correspondence")
    for (sym, ev, thms) in correspondenceItems do
        w.WriteStartObject()
        w.WriteString("clefSymbol", sym)
        w.WriteString("tier2AndRuntimeEvidence", ev)
        w.WriteString("rocqTheorems", thms)
        w.WriteEndObject()
    w.WriteEndArray()

    w.WriteStartObject("sourceProofReceipt")
    w.WriteString("fidelityCryptographyHeadSha", receipt.FidelityCryptographyHeadSha)
    w.WriteString("arithmeticClefSha256", receipt.ArithmeticClefSha256)
    w.WriteString("experimentClefSha256", receipt.ExperimentClefSha256)
    w.WriteString("bfvProviderClefSha256", receipt.BfvProviderClefSha256)
    w.WriteString("packedBatchClefSha256", receipt.PackedBatchClefSha256)
    w.WriteString("programClefSha256", receipt.ProgramClefSha256)
    w.WriteString("callableInterfaceDigest", receipt.CallableInterfaceDigest)
    w.WriteString("mlirSha256", receipt.MlirSha256)
    w.WriteString("elfBinarySha256", receipt.ElfBinarySha256)
    w.WriteString("rocqSourceSha256", receipt.RocqSourceSha256)
    w.WriteString("rocqSourceMd5", receipt.RocqSourceMd5)
    w.WriteString("rocqGlobMd5", receipt.RocqGlobMd5)
    w.WriteEndObject()

    w.WriteEndObject()
    w.Flush()
    let jsonText = Encoding.UTF8.GetString(ms.ToArray()) + "\n"

    let sb = StringBuilder()
    sb.AppendLine("# HelloFHE BFV Substantiation Dossier (`HelloFHE#4`, `Fidelity.Cryptography#25`)") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("Mechanically generated by `tests/HelloFHE.Validation` — do not hand-edit.") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## Open") |> ignore
    for (id, desc) in openItems do
        sb.AppendLine($"- `{id}`: {desc}") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("### Compiler `clef.dossier.v1` `open[]` Breakdown") |> ignore
    for e in condBoundsEntries do
        let sites = match e.CoveredSites with Some c -> $"{c}" | None -> "?"
        let ro = String.Join("; ", e.RestsOn)
        sb.AppendLine($"- `conditional_bounds` on `{e.FunctionName}` (coveredSites={sites}, restsOn=[{ro}])") |> ignore
    sb.AppendLine($"- `extern_ffi` (`abi=[{externAbis}]`, `restsOn=[{externRestsOn}]`): {externFfiEntries.Length} entries across named HelloFHE closures `[{namedExternFns}]` and anonymous lambdas (see `clef#234`).") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## Falsified (Negative Controls)") |> ignore
    for (id, kind, observed) in falsifiedRecords do
        sb.AppendLine($"- **{id}** (`{kind}`): {observed}") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## Checks") |> ignore
    sb.AppendLine($"- Compiler: `{clefVersion}` | Target ELF: `{elfTargetLine}`") |> ignore
    sb.AppendLine($"- Increment 1 boundary & parser fixtures: `{boundaryFixtureCount}` checks passed") |> ignore
    sb.AppendLine($"- Clef ProofKernel: {proofKernelSummary}") |> ignore
    sb.AppendLine($"- Synchronous BFV runs (`0->0`, `6->42`, `100->10100`, `N=8192` admitted BEHZ RNS & `N=256` scalar, PK & SK): `{syncLineCount}/12` passed with non-identity ciphertexts and exact resource conservation") |> ignore
    sb.AppendLine($"- Stage-failure cleanup controls (stages 1..7 incl. exit 8 mismatch, N=8192 Add fault, OOB): `{faultLineCount}` passed with zero leaked resources") |> ignore
    sb.AppendLine($"- Increment 4-5 packed SIMD (`[0,6,100]`, active lengths `1/3/S-1/S`, split `S+1`, zero-pad, relin vs unrelin, L1-tiled vs untiled NTT, negative controls): `{packedCheckCount}` passed; `{benchOpsCount}` separate packing/tiling benchmark primitives verified") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## Guarantees") |> ignore
    sb.AppendLine($"- Clef ProofKernel: {proofKernelSummary}") |> ignore
    sb.AppendLine("- Zero-axiom Rocq 9.3.0 (`rocqchk -norec` + `FSharp.Data.Rocq`, `Closed under the global context`, scalar-Z algebraic scope):") |> ignore
    for thm in rocqTheorems do
        sb.AppendLine($"  - `{thm}`") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## RestsOn") |> ignore
    for r in restsOnItems do
        sb.AppendLine($"- {r}") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## CORRESPONDENCE") |> ignore
    sb.AppendLine("| Clef Symbol / Scope | Tier 2 & Runtime Evidence | Rocq Theorems |") |> ignore
    sb.AppendLine("| --- | --- | --- |") |> ignore
    for (sym, ev, thms) in correspondenceItems do
        sb.AppendLine($"| `{sym}` | {ev} | {thms} |") |> ignore
    sb.AppendLine() |> ignore
    sb.AppendLine("## SourceProofReceipt") |> ignore
    sb.AppendLine($"- `Fidelity.Cryptography` HEAD: `{receipt.FidelityCryptographyHeadSha}`") |> ignore
    sb.AppendLine($"- `src/Arithmetic.clef` SHA-256: `{receipt.ArithmeticClefSha256}`") |> ignore
    sb.AppendLine($"- `src/Experiment.clef` SHA-256: `{receipt.ExperimentClefSha256}`") |> ignore
    sb.AppendLine($"- `src/BfvProvider.clef` SHA-256: `{receipt.BfvProviderClefSha256}`") |> ignore
    sb.AppendLine($"- `src/PackedBatch.clef` SHA-256: `{receipt.PackedBatchClefSha256}`") |> ignore
    sb.AppendLine($"- `src/Program.clef` SHA-256: `{receipt.ProgramClefSha256}`") |> ignore
    sb.AppendLine($"- `callableInterfaceDigest`: `{receipt.CallableInterfaceDigest}`") |> ignore
    sb.AppendLine($"- Single-compile MLIR SHA-256: `{receipt.MlirSha256}`") |> ignore
    sb.AppendLine($"- Native ELF SHA-256: `{receipt.ElfBinarySha256}`") |> ignore
    sb.AppendLine($"- `HelloFheBfv.v` SHA-256: `{receipt.RocqSourceSha256}` | MD5: `{receipt.RocqSourceMd5}` | `.glob` MD5: `{receipt.RocqGlobMd5}`") |> ignore
    (jsonText, sb.ToString())

let private runSuite (repoRoot: string) (rebindDossier: bool) : int =
    let mutable passed = 0
    let mutable failed = 0
    let notes = ResizeArray<string>()
    let falsified = ResizeArray<string * string * string>()
    let record (ok: bool) (label: string) (detail: string) =
        if ok then
            passed <- passed + 1
            if not (String.IsNullOrWhiteSpace(detail)) then notes.Add($"[OK] {label}: {detail}")
        else
            failed <- failed + 1
            notes.Add($"[FAIL] {label}: {detail}")

    // 1. Hygiene (#1, #2): Zero Python files & retired docs/
    match runProcess "git" repoRoot [ "ls-files"; "*.py" ] 15_000 None with
    | Ok r when r.ExitCode = 0 ->
        let trackedPy = r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        record (trackedPy.Length = 0) "Hygiene#1 tracked *.py" $"trackedPy={trackedPy.Length}"
    | _ -> record false "Hygiene#1 tracked *.py" "git ls-files failed"

    let diskPy =
        Directory.EnumerateFiles(repoRoot, "*.py", SearchOption.AllDirectories)
        |> Seq.filter (fun p -> not (p.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}")))
        |> Seq.toArray
    record (diskPy.Length = 0) "Hygiene#1 on-disk *.py" $"diskPy={diskPy.Length}"
    record (not (Directory.Exists(Path.Combine(repoRoot, "docs")))) "Hygiene#2 docs/ retired" "docs/ absent"

    // Pin sibling Fidelity.Cryptography revision
    let cryptoRepoDir = Path.GetFullPath(Path.Combine(repoRoot, "../Fidelity.Cryptography"))
    let cryptoHeadSha =
        match runProcess "git" cryptoRepoDir [ "rev-parse"; "HEAD" ] 15_000 None with
        | Ok r when r.ExitCode = 0 -> r.StdOut.Trim()
        | _ -> ""
    record (cryptoHeadSha.Length = 40) "Sibling Fidelity.Cryptography revision" $"HEAD={cryptoHeadSha}"

    // 2. Resolve clef binary ONCE and use that exact path for both hashing and execution
    let clefPathOpt =
        resolveExecutable "clef" [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin/clef")
            "/usr/local/bin/clef"
        ]
    match clefPathOpt with
    | None ->
        record false "Compiler identity" "Could not locate clef binary."
        Console.WriteLine($"[FAIL] HelloFHE Validation: passed={passed}, failed={failed}")
        1
    | Some clefBin ->
        let clefSha = sha256File clefBin
        let clefVersion =
            match runProcess clefBin repoRoot [ "--version" ] 15_000 None with
            | Ok r when r.ExitCode = 0 -> r.StdOut.Trim()
            | _ -> ""
        record (clefVersion <> "" && clefSha <> "") "Compiler identity" $"path={clefBin}, version='{clefVersion}', sha256={clefSha.Substring(0, 16)}..."

        let tempDir = Path.Combine(Path.GetTempPath(), $"hellofhe-val-{Guid.NewGuid():N}")
        Directory.CreateDirectory(tempDir) |> ignore
        try
            // 3. Single-compile MLIR + clef.dossier.v1 (--emit-ir --emit-dossier --audit-proofs --no-cache)
            let mlirPath = Path.Combine(tempDir, "hellofhe.mlir")
            let clefDossierPath = Path.Combine(tempDir, "clef-dossier.json")
            let binaryPath = Path.Combine(tempDir, "hellofhe-reference")
            let mutable clefSummary : CompilerProofSummary = {
                AdmissionVerdict = "unknown"
                CallableInterfaceDigest = ""
                ObligationsTotal = 0
                ObligationsStatic = 0
                ObligationsPending = -1
                ContractsTotal = 0
                ContractsProved = 0
                ContractsT2 = 0
                ContractsT4 = 0
                ContractsRefuted = -1
                ContractsUnsettled = -1
                OpenEntries = []
            }
            let mutable mlirSha = ""
            let mutable elfSha = ""
            let mutable elfTargetLine = "unknown"

            match runProcess clefBin repoRoot [ "compile"; "HelloFHE.fidproj"; "--emit-ir"; "--emit-dossier"; clefDossierPath; "--audit-proofs"; "--no-cache"; "-o"; mlirPath ] 180_000 None with
            | Error err -> record false "Tier 1-2 MLIR+dossier compile" err
            | Ok r when r.TimedOut -> record false "Tier 1-2 MLIR+dossier compile" "timed out"
            | Ok r when r.ExitCode <> 0 -> record false "Tier 1-2 MLIR+dossier compile" $"exit={r.ExitCode}: {r.StdErr}{r.StdOut}"
            | Ok _ ->
                if File.Exists(mlirPath) && File.Exists(clefDossierPath) then
                    mlirSha <- sha256File mlirPath
                    use doc = JsonDocument.Parse(File.ReadAllText(clefDossierPath))
                    let root = doc.RootElement
                    let pkg = root.GetProperty("package")
                    let sum = root.GetProperty("summary")
                    let openList = ResizeArray<CompilerOpenEntry>()
                    for item in root.GetProperty("open").EnumerateArray() do
                        let kind = match item.GetProperty("kind").GetString() with null -> "" | s -> s
                        let fnName = match item.GetProperty("function").GetString() with null -> "" | s -> s
                        let mutable abiProp = Unchecked.defaultof<JsonElement>
                        let abiOpt =
                            if item.TryGetProperty("abi", &abiProp) then
                                match abiProp.GetString() with null -> None | s -> Some s
                            else None
                        let mutable sitesProp = Unchecked.defaultof<JsonElement>
                        let sitesOpt =
                            if item.TryGetProperty("coveredSites", &sitesProp) then Some (sitesProp.GetInt32())
                            else None
                        let roList = ResizeArray<string>()
                        let mutable roProp = Unchecked.defaultof<JsonElement>
                        if item.TryGetProperty("restsOn", &roProp) then
                            for r in roProp.EnumerateArray() do
                                match r.GetString() with null -> () | s -> roList.Add(s)
                        openList.Add({ Kind = kind; FunctionName = fnName; Abi = abiOpt; CoveredSites = sitesOpt; RestsOn = Seq.toList roList })
                    clefSummary <- {
                        AdmissionVerdict = match root.GetProperty("admissionVerdict").GetString() with null -> "unknown" | s -> s
                        CallableInterfaceDigest = match pkg.GetProperty("callableInterfaceDigest").GetString() with null -> "" | s -> s
                        ObligationsTotal = sum.GetProperty("obligationsTotal").GetInt32()
                        ObligationsStatic = sum.GetProperty("obligationsStatic").GetInt32()
                        ObligationsPending = sum.GetProperty("obligationsPending").GetInt32()
                        ContractsTotal = sum.GetProperty("contractsTotal").GetInt32()
                        ContractsProved = sum.GetProperty("contractsProved").GetInt32()
                        ContractsT2 = sum.GetProperty("contractsT2").GetInt32()
                        ContractsT4 = sum.GetProperty("contractsT4").GetInt32()
                        ContractsRefuted = sum.GetProperty("contractsRefuted").GetInt32()
                        ContractsUnsettled = sum.GetProperty("contractsUnsettled").GetInt32()
                        OpenEntries = Seq.toList openList
                    }
                    let verdictOk = clefSummary.AdmissionVerdict = "admitted" || clefSummary.AdmissionVerdict = "admitted_with_open_assumptions"
                    let proofOk =
                        verdictOk
                        && clefSummary.ContractsRefuted = 0
                        && clefSummary.ContractsUnsettled = 0
                        && clefSummary.ContractsProved = clefSummary.ContractsTotal
                        && clefSummary.ContractsProved >= 104
                    record proofOk "Tier 1-2 ProofKernel + MLIR" $"verdict={clefSummary.AdmissionVerdict}, obligations={clefSummary.ObligationsStatic}/{clefSummary.ObligationsTotal} static (pending={clefSummary.ObligationsPending}), proved={clefSummary.ContractsProved}/{clefSummary.ContractsTotal} (T2={clefSummary.ContractsT2}, T4={clefSummary.ContractsT4}, refuted={clefSummary.ContractsRefuted}, unsettled={clefSummary.ContractsUnsettled}), open[]={clefSummary.OpenEntries.Length}, iface={clefSummary.CallableInterfaceDigest}, mlir={mlirSha.Substring(0, 12)}..."
                else
                    record false "Tier 1-2 ProofKernel + MLIR" "MLIR or dossier JSON missing after compile"

            // 4. Compile native ELF executable and inspect ELF header (class/machine/OS)
            match runProcess clefBin repoRoot [ "compile"; "HelloFHE.fidproj"; "--audit-proofs"; "--no-cache"; "-o"; binaryPath ] 180_000 None with
            | Error err -> record false "Native ELF compile" err
            | Ok r when r.TimedOut -> record false "Native ELF compile" "timed out"
            | Ok r when r.ExitCode <> 0 -> record false "Native ELF compile" $"exit={r.ExitCode}: {r.StdErr}{r.StdOut}"
            | Ok _ ->
                if File.Exists(binaryPath) then
                    elfSha <- sha256File binaryPath
                    match runProcess "readelf" repoRoot [ "-h"; binaryPath ] 15_000 None with
                    | Ok hdr when hdr.ExitCode = 0 ->
                        let lines = hdr.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries) |> Array.map (fun s -> s.Trim())
                        let findField (pfx: string) = lines |> Array.tryFind (fun l -> l.StartsWith(pfx, StringComparison.Ordinal)) |> Option.defaultValue ""
                        let cls = findField "Class:"
                        let osabi = findField "OS/ABI:"
                        let mach = findField "Machine:"
                        elfTargetLine <- $"{cls} | {osabi} | {mach}"
                        let elfOk = cls.Contains("ELF64") && mach.Contains("X86-64")
                        record elfOk "Native ELF identity" $"{elfTargetLine}, sha256={elfSha.Substring(0, 12)}..."
                    | _ -> record false "Native ELF identity" "readelf -h failed"
                else
                    record false "Native ELF compile" "binary missing"

            // 5. Increment 1 boundary checks + default BFV 6->42 smoke
            let mutable boundaryFixtureCount = 0
            let mutable syncCount = 0
            let mutable faultCount = 0
            let mutable packedCheckCount = 0
            let mutable benchOpsCount = 0
            if File.Exists(binaryPath) then
                match checkBoundaryOutputs binaryPath repoRoot with
                | Ok details ->
                    boundaryFixtureCount <- details.Length
                    record true "Increment 1 boundary fixtures" (String.Join(", ", details))
                | Error err -> record false "Increment 1 boundary fixtures" err

                match runProcess binaryPath repoRoot [] 120_000 None with
                | Ok smoke when smoke.ExitCode = 0 && smoke.StdOut.Trim() = "HelloFHE BFV (N=8192, t=65537): 6 * 6 + 6 = 42" ->
                    record true "Increment 3 default BFV greeting (6->42)" (smoke.StdOut.Trim())
                | Ok smoke -> record false "Increment 3 default BFV greeting (6->42)" $"exit={smoke.ExitCode}, out='{smoke.StdOut.Trim()}'"
                | Error err -> record false "Increment 3 default BFV greeting (6->42)" err

                // 6. Increment 3 synchronous BFV greeting: 0->0, 6->42, 100->10100 across N=8192 BEHZ RNS (PK/SK) & N=256 scalar (PK/SK)
                match runProcess binaryPath repoRoot [ "--fhe-sync" ] 240_000 None with
                | Error err -> record false "Increment 3 --fhe-sync (0/6/100)" err
                | Ok r when r.TimedOut -> record false "Increment 3 --fhe-sync (0/6/100)" "timed out"
                | Ok r ->
                    let lines = r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries) |> Array.map (fun s -> s.Trim())
                    let expectedOk (l: string) =
                        l.StartsWith("FHE:", StringComparison.Ordinal)
                        && l.Contains(":exit=0:clients=1/1:evals=1/1:cts=3/3:sk=1:nonId=1:conserved=1", StringComparison.Ordinal)
                    let okLines = lines |> Array.filter expectedOk
                    syncCount <- okLines.Length
                    let syncOk = r.ExitCode = 0 && lines.Length = 12 && okLines.Length = 12
                    record syncOk "Increment 3 --fhe-sync (0/6/100 N=8192 RNS + N=256 scalar, PK/SK)" $"{okLines.Length}/12 runs exact with non-identity ciphertexts & 3/3 ct retirement"

                // 7. Increment 3 stage-failure cleanup controls (stages 1..7 incl. exit 8 mismatch + N=8192 Add fault + OOB)
                match runProcess binaryPath repoRoot [ "--fhe-faults" ] 180_000 None with
                | Error err -> record false "Increment 3 --fhe-faults" err
                | Ok r when r.TimedOut -> record false "Increment 3 --fhe-faults" "timed out"
                | Ok r ->
                    let lines = r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries) |> Array.map (fun s -> s.Trim())
                    let expectedFaultSubstrings = [|
                        "FHE:fault-stage1:x=6:exit=3:clients=0/0:evals=0/0:cts=0/0:sk=1:nonId=0:conserved=1"
                        "FHE:fault-stage2:x=6:exit=4:clients=1/1:evals=0/0:cts=0/0:sk=1:nonId=0:conserved=1"
                        "FHE:fault-stage3:x=6:exit=5:clients=1/1:evals=1/1:cts=0/0:sk=1:nonId=0:conserved=1"
                        "FHE:fault-stage4:x=6:exit=6:clients=1/1:evals=1/1:cts=1/1:sk=1:nonId=1:conserved=1"
                        "FHE:fault-stage5:x=6:exit=6:clients=1/1:evals=1/1:cts=2/2:sk=1:nonId=1:conserved=1"
                        "FHE:fault-stage6:x=6:exit=7:clients=1/1:evals=1/1:cts=3/3:sk=1:nonId=1:conserved=1"
                        "FHE:fault-stage7:x=6:exit=8:clients=1/1:evals=1/1:cts=3/3:sk=1:nonId=1:conserved=1"
                        "FHE:fault-rns8192-stage5:x=6:exit=6:clients=1/1:evals=1/1:cts=2/2:sk=1:nonId=1:conserved=1"
                        "FHE:fault-oob:x=101:exit=2:clients=0/0:evals=0/0:cts=0/0:sk=1:nonId=0:conserved=1"
                    |]
                    let okFault = r.ExitCode = 0 && lines = expectedFaultSubstrings
                    faultCount <- if okFault then lines.Length else 0
                    record okFault "Increment 3 stage-failure cleanup controls" $"{faultCount}/9 stage faults (incl. exit 8 mismatch & N=8192 Add fault) retired all partial resources"
                    if okFault then
                        falsified.Add(("FAULT-STAGES-1..7+RNS8192+OOB", "StageFailureCleanup", "All 7 injected stage failures (exit 3,4,5,6,6,7,8), N=8192 Add fault (exit 6), and OOB input (exit 2) retired all clients/evaluators/ciphertexts and zeroized secret key."))

                // 7b. Increment 4-5 packed SIMD batching ([0,6,100], 1/3/S-1/S, split S+1, zero-pad, relin vs unrelin, L1-tiled vs untiled NTT)
                match runProcess binaryPath repoRoot [ "--fhe-packed" ] 240_000 None with
                | Error err -> record false "Increment 4-5 --fhe-packed" err
                | Ok r when r.TimedOut -> record false "Increment 4-5 --fhe-packed" "timed out"
                | Ok r ->
                    let lines = r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries) |> Array.map (fun s -> s.Trim())
                    let okCount = lines |> Array.filter (fun l -> l.StartsWith("PACKED:OK:", StringComparison.Ordinal)) |> Array.length
                    let failCount = lines |> Array.filter (fun l -> l.StartsWith("PACKED:FAIL:", StringComparison.Ordinal)) |> Array.length
                    let hasSummary = lines |> Array.exists (fun l -> l = "PACKED_SUMMARY:passed=12:failed=0")
                    let packedOk = r.ExitCode = 0 && okCount = 12 && failCount = 0 && hasSummary
                    packedCheckCount <- if packedOk then okCount else 0
                    record packedOk "Increment 4-5 --fhe-packed (SIMD [0,6,100], 1/3/S-1/S, S+1, zero-pad, relin, tiled NTT)" $"{okCount}/12 packed checks passed (failed={failCount})"

                // 7c. Separate Cryptographic-SIMD (packing) vs Cache-Aware NTT Tiling benchmarks (median, p95, throughput/lane, peak live bytes, copied bytes)
                let runTimedBench (opName: string) (iters: int) : Result<float * int64 * string, string> =
                    let psi = ProcessStartInfo()
                    psi.FileName <- binaryPath
                    psi.WorkingDirectory <- repoRoot
                    psi.RedirectStandardOutput <- true
                    psi.RedirectStandardError <- true
                    psi.UseShellExecute <- false
                    psi.CreateNoWindow <- true
                    psi.ArgumentList.Add("--bench")
                    psi.ArgumentList.Add(opName)
                    psi.ArgumentList.Add($"{iters}")
                    try
                        let sw = Stopwatch.StartNew()
                        match Process.Start(psi) with
                        | null -> Error $"Failed to start benchmark '{opName}'."
                        | proc ->
                            use proc = proc
                            let outTask = proc.StandardOutput.ReadToEndAsync()
                            let errTask = proc.StandardError.ReadToEndAsync()
                            let mutable peakBytes = 0L
                            let sampleVmHwm () =
                                try
                                    let statusPath = $"/proc/{proc.Id}/status"
                                    if File.Exists(statusPath) then
                                        for line in File.ReadLines(statusPath) do
                                            if line.StartsWith("VmHWM:", StringComparison.Ordinal) || line.StartsWith("VmRSS:", StringComparison.Ordinal) then
                                                let toks = line.Split([| ' '; '\t' |], StringSplitOptions.RemoveEmptyEntries)
                                                if toks.Length >= 2 then
                                                    let mutable kb = 0L
                                                    if Int64.TryParse(toks.[1], &kb) then
                                                        let b = kb * 1024L
                                                        if b > peakBytes then peakBytes <- b
                                with _ -> ()
                            while not (proc.WaitForExit(2)) do
                                sampleVmHwm ()
                                if sw.ElapsedMilliseconds > 180_000L then
                                    try proc.Kill(true) with _ -> ()
                            sampleVmHwm ()
                            sw.Stop()
                            if proc.ExitCode <> 0 then
                                Error $"{opName} failed (exit={proc.ExitCode}): {errTask.Result}{outTask.Result}"
                            else
                                Ok (sw.Elapsed.TotalMilliseconds / float iters, peakBytes, outTask.Result)
                    with ex ->
                        Error $"Benchmark '{opName}' exception: {ex.Message}"

                let measureBench (opName: string) (iters: int) (trials: int) : Result<float * float * float * int64 * int64 * string, string> =
                    let samplesMs = ResizeArray<float>()
                    let mutable peakRssBytes = 0L
                    let mutable outBytesPerEval = 0L
                    let mutable lanesPerEval = 0L
                    let mutable accTag = ""
                    let mutable errOpt : string option = None
                    for _ = 1 to trials do
                        if errOpt.IsNone then
                            match runTimedBench opName iters with
                            | Error err -> errOpt <- Some err
                            | Ok (msPerIter, rssB, stdOut) ->
                                if rssB > peakRssBytes then peakRssBytes <- rssB
                                let benchLine =
                                    stdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                                    |> Array.tryFind (fun l -> l.StartsWith($"BENCH:{opName}:", StringComparison.Ordinal))
                                match benchLine with
                                | None -> errOpt <- Some $"{opName} missing BENCH output line"
                                | Some bl ->
                                    let parts = bl.Split(':')
                                    for p in parts do
                                        if p.StartsWith("lanes=", StringComparison.Ordinal) then lanesPerEval <- Int64.Parse(p.Substring(6))
                                        elif p.StartsWith("outBytes=", StringComparison.Ordinal) then outBytesPerEval <- Int64.Parse(p.Substring(9))
                                        elif p.StartsWith("acc=", StringComparison.Ordinal) then accTag <- p.Substring(4)
                                    samplesMs.Add(msPerIter)
                    match errOpt with
                    | Some err -> Error err
                    | None ->
                        let sorted = samplesMs.ToArray() |> Array.sort
                        let med = sorted.[sorted.Length / 2]
                        let p95Idx = min (sorted.Length - 1) (int (Math.Ceiling(0.95 * float sorted.Length)) - 1)
                        let p95 = sorted.[max 0 p95Idx]
                        let lanesPerSec = if med > 0.0 then (float lanesPerEval) / (med / 1000.0) else 0.0
                        Ok (med, p95, lanesPerSec, peakRssBytes, outBytesPerEval, accTag)

                match measureBench "scalar-rns8192" 2 5,
                      measureBench "packed-rns8192-relin" 2 5,
                      measureBench "ntt-untiled8192" 20 5,
                      measureBench "ntt-tiled8192" 20 5 with
                | Ok (scMed, scP95, scLps, scRss, scCp, _),
                  Ok (pkMed, pkP95, pkLps, pkRss, pkCp, _),
                  Ok (unMed, unP95, unLps, unRss, unCp, unAcc),
                  Ok (tiMed, tiP95, tiLps, tiRss, tiCp, tiAcc) ->
                    let packGain = if scLps > 0.0 then pkLps / scLps else 0.0
                    let tileRatio = if tiMed > 0.0 then unMed / tiMed else 0.0
                    let benchOk = packGain > 1000.0 && unAcc = tiAcc && pkRss > 0L && tiRss > 0L
                    benchOpsCount <- if benchOk then 4 else 0
                    record benchOk "Increment 5 separate packing vs cache-tiling benchmarks" (
                        $"PACKING_SIMD: scalar(1 lane) med={scMed:F2}ms p95={scP95:F2}ms thr={scLps:F1} lanes/s rss={scRss}B copied={scCp}B vs packed(8192 lanes,relin) med={pkMed:F2}ms p95={pkP95:F2}ms thr={pkLps:F0} lanes/s rss={pkRss}B copied={pkCp}B (packingGain={packGain:F1}x/lane) | CACHE_TILING_NTT8192: untiled med={unMed:F3}ms p95={unP95:F3}ms thr={unLps:F0} lanes/s rss={unRss}B copied={unCp}B vs L1-tiled med={tiMed:F3}ms p95={tiP95:F3}ms thr={tiLps:F0} lanes/s rss={tiRss}B copied={tiCp}B (ratio={tileRatio:F2}x, accMatch={unAcc = tiAcc})")
                | r1, r2, r3, r4 ->
                    record false "Increment 5 separate packing vs cache-tiling benchmarks" $"Bench failure: {r1} | {r2} | {r3} | {r4}"

            // 8. Zero-axiom Rocq 9.3.0 + rocqchk -norec + FSharp.Data.Rocq
            let rocqDir = Path.Combine(repoRoot, "proofs/rocq")
            let rocqSrc = Path.Combine(rocqDir, "HelloFheBfv.v")
            let rocqGlob = Path.Combine(rocqDir, "HelloFheBfv.glob")
            let requiredTheorems = [
                "arithmetic_admitted_bounds"
                "arithmetic_fixtures_exact"
                "bfv_hello_fhe_t65537_admits_all_outputs"
                "bfv_decode_margin_exact"
                "bfv_unrelin_square_add_phase_identity"
                "bfv_unrelin_phase_expansion_exact"
                "bfv_unrelin_decode_under_margin"
            ]
            let mutable rocqSrcSha = ""
            let mutable rocqSrcMd5 = ""
            let mutable rocqGlobMd5 = ""
            match runProcess "rocq" rocqDir [ "compile"; "-Q"; "."; "HelloFheProofs"; "HelloFheBfv.v" ] 60_000 None with
            | Ok rc when rc.ExitCode = 0 ->
                match runProcess "rocqchk" rocqDir [ "-Q"; "."; "HelloFheProofs"; "-norec"; "HelloFheProofs.HelloFheBfv" ] 60_000 None with
                | Ok chk when chk.ExitCode = 0 && (chk.StdOut + "\n" + chk.StdErr).Contains("Modules were successfully checked", StringComparison.Ordinal) ->
                    let script =
                        "From HelloFheProofs Require Import HelloFheBfv.\n"
                        + String.Join("\n", requiredTheorems |> List.map (fun t -> $"Print Assumptions {t}."))
                        + "\n"
                    match runProcess "rocq" rocqDir [ "repl"; "-Q"; "."; "HelloFheProofs"; "-q" ] 60_000 (Some script) with
                    | Ok rep when rep.ExitCode = 0 ->
                        let closedCount =
                            rep.StdOut.Split([| '\r'; '\n' |])
                            |> Array.filter (fun l -> l.Contains("Closed under the global context", StringComparison.Ordinal))
                            |> Array.length
                        let coqProj = Path.Combine(rocqDir, "_CoqProject")
                        match load coqProj with
                        | Result.Error failures ->
                            record false "Tier 3-4 FSharp.Data.Rocq load" $"load failed: {failures.Length} failure(s)"
                        | Result.Ok proj ->
                            let rocqFile = proj.Files.[0]
                            let assumptions =
                                proj.Declarations
                                |> Array.filter (fun d -> d.Declaration.Category = Category.Assumption)
                            let badEndings =
                                proj.Declarations
                                |> Array.collect (fun d -> d.Declaration.Proofs)
                                |> Array.filter (fun p -> p.Ending <> ProofEnding.Qed && p.Ending <> ProofEnding.Defined && p.Ending <> ProofEnding.ProofTerm)
                            let parsedNames =
                                proj.Declarations
                                |> Array.choose (fun d -> if d.Declaration.Category = Category.Theorem then d.Declaration.Name else None)
                                |> Set.ofArray
                            let allParsed = requiredTheorems |> List.forall (fun t -> parsedNames.Contains(t))
                            let noAdmit = not ((File.ReadAllText(rocqSrc)).Contains("Admitted.", StringComparison.Ordinal))
                            let rocqOk =
                                closedCount = requiredTheorems.Length
                                && allParsed && noAdmit
                                && rocqFile.GlobStatus = GlobStatus.Current
                                && assumptions.Length = 0
                                && badEndings.Length = 0
                            rocqSrcSha <- sha256File rocqSrc
                            rocqSrcMd5 <- rocqFile.Digest
                            rocqGlobMd5 <- rocqFile.GlobDigest
                            record rocqOk "Tier 3-4 Rocq 9.3.0 + FSharp.Data.Rocq" $"{closedCount}/{requiredTheorems.Length} algebraic theorems 'Closed under the global context', rocqchk -norec PASS, glob={rocqFile.GlobStatus}, assumptions={assumptions.Length}, nonQed={badEndings.Length}"
                    | _ -> record false "Tier 3-4 Rocq Print Assumptions" "rocq repl failed"
                | Ok chk -> record false "Tier 3-4 rocqchk -norec" $"exit={chk.ExitCode}: {chk.StdErr}{chk.StdOut}"
                | Error err -> record false "Tier 3-4 rocqchk -norec" err
            | Ok rc -> record false "Tier 3-4 rocq compile" $"exit={rc.ExitCode}: {rc.StdErr}{rc.StdOut}"
            | Error err -> record false "Tier 3-4 rocq compile" err

            // 9. Real-source discriminating negative controls (mutating REAL HelloFHE sources!)
            let runArithMut (mutName: string) (oldText: string) (newText: string) =
                let mutDir = Path.Combine(tempDir, mutName)
                copyHelloFheProjectForMutation repoRoot mutDir
                let p = Path.Combine(mutDir, "src/Arithmetic.clef")
                let src = File.ReadAllText(p)
                if not (src.Contains(oldText, StringComparison.Ordinal)) then
                    record false mutName "Target snippet not found in real src/Arithmetic.clef"
                else
                    File.WriteAllText(p, src.Replace(oldText, newText, StringComparison.Ordinal))
                    match runProcess clefBin mutDir [ "compile"; "HelloFHE.fidproj"; "--audit-proofs"; "--no-cache"; "-o"; Path.Combine(mutDir, "mut-bin") ] 180_000 None with
                    | Ok r ->
                        let combined = r.StdOut + "\n" + r.StdErr
                        let caught = r.ExitCode <> 0 && combined.Contains("CCS8483", StringComparison.Ordinal) && combined.Contains("PreconditionUnsettled", StringComparison.Ordinal)
                        record caught mutName $"exit={r.ExitCode}, caught CCS8483 [PreconditionUnsettled]={caught}"
                        if caught then falsified.Add((mutName, "RangeGuardMutation", "Rejected by Clef ProofKernel with CCS8483 [PreconditionUnsettled]."))
                    | Error err -> record false mutName err

            runArithMut "MUT-1A-UPPER-GUARD" "if x < 0 || x > 100 then" "if x < 0 || x > 101 then"
            runArithMut "MUT-1B-LOWER-GUARD" "if x < 0 || x > 100 then" "if x < -1 || x > 100 then"

            // MUT-2: Omit `release squared` on Add failure in REAL src/Arithmetic.clef -> verify --fhe-faults catches leaked ciphertext!
            let mutLeakDir = Path.Combine(tempDir, "mut-cleanup-leak")
            copyHelloFheProjectForMutation repoRoot mutLeakDir
            let leakArithPath = Path.Combine(mutLeakDir, "src/Arithmetic.clef")
            let leakOrig = File.ReadAllText(leakArithPath)
            let leakTarget = "| Error failure ->\n                release squared\n                Error failure"
            if not (leakOrig.Contains(leakTarget, StringComparison.Ordinal)) then
                record false "MUT-2-CLEANUP-LEAK" "Target release squared snippet not found in real src/Arithmetic.clef"
            else
                File.WriteAllText(leakArithPath, leakOrig.Replace(leakTarget, "| Error failure ->\n                Error failure", StringComparison.Ordinal))
                let leakBin = Path.Combine(mutLeakDir, "leak-bin")
                match runProcess clefBin mutLeakDir [ "compile"; "HelloFHE.fidproj"; "--no-cache"; "-o"; leakBin ] 180_000 None with
                | Ok r when r.ExitCode = 0 && File.Exists(leakBin) ->
                    match runProcess leakBin mutLeakDir [ "--fhe-faults" ] 180_000 None with
                    | Ok fr ->
                        let caughtLeak =
                            fr.ExitCode <> 0
                            && fr.StdOut.Contains("fault-stage5:x=6:exit=6:clients=1/1:evals=1/1:cts=2/1:sk=1:nonId=1:conserved=0", StringComparison.Ordinal)
                        record caughtLeak "MUT-2-CLEANUP-LEAK" $"Omitting release squared on Add failure caught by --fhe-faults (cts=2/1, conserved=0): {caughtLeak}"
                        if caughtLeak then falsified.Add(("MUT-2-CLEANUP-LEAK", "StageCleanupLeak", "Removing `release squared` on Add failure in src/Arithmetic.clef caught with cts=2/1, conserved=0."))
                    | Error err -> record false "MUT-2-CLEANUP-LEAK" err
                | Ok r -> record false "MUT-2-CLEANUP-LEAK" $"Mutated binary failed to build: {r.StdErr}{r.StdOut}"
                | Error err -> record false "MUT-2-CLEANUP-LEAK" err

            // MUT-4A/B/C: Real-source packed SIMD / NTT mutation controls on src/PackedBatch.clef!
            let runPackedMut (mutName: string) (category: string) (oldText: string) (newText: string) (expectedFailTag: string) =
                let mutDir = Path.Combine(tempDir, mutName)
                copyHelloFheProjectForMutation repoRoot mutDir
                let p = Path.Combine(mutDir, "src/PackedBatch.clef")
                let src = File.ReadAllText(p)
                if not (src.Contains(oldText, StringComparison.Ordinal)) then
                    record false mutName $"Target snippet not found in real src/PackedBatch.clef"
                else
                    File.WriteAllText(p, src.Replace(oldText, newText, StringComparison.Ordinal))
                    let mutBin = Path.Combine(mutDir, "mut-packed-bin")
                    match runProcess clefBin mutDir [ "compile"; "HelloFHE.fidproj"; "--no-cache"; "-o"; mutBin ] 180_000 None with
                    | Ok r when r.ExitCode = 0 && File.Exists(mutBin) ->
                        match runProcess mutBin mutDir [ "--fhe-packed" ] 240_000 None with
                        | Ok pr ->
                            let caught = pr.ExitCode <> 0 && pr.StdOut.Contains(expectedFailTag, StringComparison.Ordinal)
                            record caught mutName $"exit={pr.ExitCode}, caught '{expectedFailTag}'={caught}"
                            if caught then falsified.Add((mutName, category, $"Mutating real src/PackedBatch.clef caught with exit={pr.ExitCode} and '{expectedFailTag}'."))
                        | Error err -> record false mutName err
                    | Ok r -> record false mutName $"Mutated binary failed to build: {r.StdErr}{r.StdOut}"
                    | Error err -> record false mutName err

            runPackedMut "MUT-4A-SLOT-ORDER" "PackedSlotOrderMutation" "let trioInputs : int array = [ 0; 6; 100 ]" "let trioInputs : int array = [ 6; 0; 100 ]" "PACKED:FAIL:packed-8192-trio-0-6-100-relin-unrelin-zeropad"
            runPackedMut "MUT-4B-ACTIVE-LENGTH" "PackedActiveLengthMutation" "let trioActiveLen = 3" "let trioActiveLen = 2" "PACKED:FAIL:packed-8192-trio-0-6-100-relin-unrelin-zeropad"
            runPackedMut "MUT-4C-TWIDDLE" "NttTwiddleMutation" "match BfvNttRnsEval.createNttPlan 8192 q0 mu0 false zeta8 with" "match BfvNttRnsEval.createNttPlan 8192 q0 mu0 false (zeta8 + 1) with" "PACKED:FAIL:ntt-8192-tiled-vs-untiled-parity"

            // 10. File-level dossier & Rocq .glob negative controls (MUT-3A/B/C) exercised through the exact positive reconciler!
            let liveReceipt : SourceProofReceipt = {
                FidelityCryptographyHeadSha = cryptoHeadSha
                ArithmeticClefSha256 = sha256File (Path.Combine(repoRoot, "src/Arithmetic.clef"))
                ExperimentClefSha256 = sha256File (Path.Combine(repoRoot, "src/Experiment.clef"))
                BfvProviderClefSha256 = sha256File (Path.Combine(repoRoot, "src/BfvProvider.clef"))
                PackedBatchClefSha256 = sha256File (Path.Combine(repoRoot, "src/PackedBatch.clef"))
                ProgramClefSha256 = sha256File (Path.Combine(repoRoot, "src/Program.clef"))
                CallableInterfaceDigest = clefSummary.CallableInterfaceDigest
                MlirSha256 = mlirSha
                ElfBinarySha256 = elfSha
                RocqSourceSha256 = rocqSrcSha
                RocqSourceMd5 = rocqSrcMd5
                RocqGlobMd5 = rocqGlobMd5
            }

            let staleRocqDir = Path.Combine(tempDir, "mut-stale-glob")
            Directory.CreateDirectory(staleRocqDir) |> ignore
            File.Copy(Path.Combine(rocqDir, "_CoqProject"), Path.Combine(staleRocqDir, "_CoqProject"))
            File.Copy(rocqGlob, Path.Combine(staleRocqDir, "HelloFheBfv.glob"))
            File.WriteAllText(Path.Combine(staleRocqDir, "HelloFheBfv.v"), File.ReadAllText(rocqSrc) + "\n(* stale-glob-perturbation *)\n")
            let staleCaught =
                match load (Path.Combine(staleRocqDir, "_CoqProject")) with
                | Result.Ok staleProj -> staleProj.Files |> Array.exists (fun f -> f.GlobStatus <> GlobStatus.Current)
                | Result.Error failures ->
                    failures |> Array.exists (fun f -> ($"{f}").Contains("GlobStaleForSource", StringComparison.Ordinal))

            let mutDossierDir = Path.Combine(tempDir, "mut-dossier")
            Directory.CreateDirectory(mutDossierDir) |> ignore
            let missingJson = Path.Combine(mutDossierDir, "missing.json")
            let missingMd = Path.Combine(mutDossierDir, "missing.md")
            let mut3MissingCaught =
                match reconcileCommittedDossierFiles missingJson missingMd "{}" "#" with
                | Error msg when msg.Contains("missing", StringComparison.Ordinal) -> true
                | _ -> false

            // Probe tamper rejection on a rendered pair BEFORE appending MUT-3 to falsified
            let (probeJson, probeMd) =
                renderDossierTexts
                    liveReceipt
                    clefVersion
                    elfTargetLine
                    clefSummary
                    requiredTheorems
                    (Seq.toList falsified)
                    boundaryFixtureCount
                    syncCount
                    faultCount
                    packedCheckCount
                    benchOpsCount
            let goodJson = Path.Combine(mutDossierDir, "good.json")
            let goodMd = Path.Combine(mutDossierDir, "good.md")
            let badJson = Path.Combine(mutDossierDir, "bad.json")
            let badMd = Path.Combine(mutDossierDir, "bad.md")
            File.WriteAllText(goodJson, probeJson)
            File.WriteAllText(goodMd, probeMd)
            File.WriteAllText(badJson, probeJson.Replace("Closed under the global context", "TAMPERED_GUARANTEE", StringComparison.Ordinal))
            File.WriteAllText(badMd, probeMd + "\n<!-- tampered -->\n")

            let mut3TamperJsonCaught =
                match reconcileCommittedDossierFiles badJson goodMd probeJson probeMd with
                | Error msg when msg.Contains("JSON", StringComparison.Ordinal) -> true
                | _ -> false
            let mut3TamperMdCaught =
                match reconcileCommittedDossierFiles goodJson badMd probeJson probeMd with
                | Error msg when msg.Contains("Markdown", StringComparison.Ordinal) -> true
                | _ -> false
            let mut3AllOk = mut3MissingCaught && mut3TamperJsonCaught && mut3TamperMdCaught && staleCaught
            record mut3AllOk "MUT-3-DOSSIER-AND-GLOB" $"missingRefused={mut3MissingCaught}, jsonTamperCaught={mut3TamperJsonCaught}, mdTamperCaught={mut3TamperMdCaught}, staleGlobCaught={staleCaught}"
            if mut3AllOk then
                falsified.Add(("MUT-3-DOSSIER-AND-GLOB", "EvidenceBindingPerturbation", "Missing dossier refused fail-closed; edited dossier JSON/Markdown rejected byte-for-byte by reconcileCommittedDossierFiles; modified .v vs .glob flagged GlobStaleForSource by FSharp.Data.Rocq."))

            // Render final dossier texts AFTER all negative controls have run
            let (renderedJson, renderedMd) =
                renderDossierTexts
                    liveReceipt
                    clefVersion
                    elfTargetLine
                    clefSummary
                    requiredTheorems
                    (Seq.toList falsified)
                    boundaryFixtureCount
                    syncCount
                    faultCount
                    packedCheckCount
                    benchOpsCount

            // 11. Fail-closed rebind (REFUSES if failed > 0!) OR byte-for-byte positive reconciliation of BOTH .json and .md!
            let committedJsonPath = Path.Combine(repoRoot, "proofs/dossiers/hellofhe-bfv-dossier.json")
            let committedMdPath = Path.Combine(repoRoot, "proofs/dossiers/hellofhe-bfv-dossier.md")
            if rebindDossier then
                if failed > 0 then
                    record false "Dossier rebind (--rebind-dossier)" $"Refused to write dossier because {failed} prior check(s) failed (fail-closed)."
                else
                    Directory.CreateDirectory(Path.Combine(repoRoot, "proofs/dossiers")) |> ignore
                    File.WriteAllText(committedJsonPath, renderedJson)
                    File.WriteAllText(committedMdPath, renderedMd)
                    record true "Dossier rebind (--rebind-dossier)" "Wrote proofs/dossiers/hellofhe-bfv-dossier.{json,md} with 12 pinned digests (failed=0)."
            else
                match reconcileCommittedDossierFiles committedJsonPath committedMdPath renderedJson renderedMd with
                | Ok () -> record true "Dossier reconciliation (positive fail-closed)" "Committed hellofhe-bfv-dossier.json and .md matched freshly rendered output byte-for-byte (12 digests + full body)."
                | Error err -> record false "Dossier reconciliation (positive fail-closed)" err
        finally
            try Directory.Delete(tempDir, true) with _ -> ()

        let statusTag = if failed = 0 then "PASS" else "FAIL"
        Console.WriteLine($"[{statusTag}] HelloFHE Increments 1, 3, 4 & 5 (Clear Reference + Synchronous BFV + Packed SIMD/NTT + Tier 1-4 Dossier): passed={passed}, failed={failed}")
        for n in notes do
            Console.WriteLine($"  - {n}")
        if failed = 0 then 0 else 1

let private extractAdmittedFnDsa512BasisText (cryptoRoot: string) (entryIndex: int) : Result<string, string> =
    let katPath =
        Path.Combine(
            cryptoRoot,
            "artifacts/upstream-cache/fixed-point-fndsa-fxp-falcon-py/84002969906f4ec97964bc1eccc3f252e29b77d8/scripts/sign_KAT.py")
    if not (File.Exists(katPath)) then
        Error $"Pinned sign_KAT.py not found at '{katPath}'."
    else
        let src = File.ReadAllText(katPath)
        let marker = "sign_KAT512 = ["
        let sIdx = src.IndexOf(marker, StringComparison.Ordinal)
        if sIdx < 0 then Error "Could not locate sign_KAT512 in sign_KAT.py"
        else
            // Walk entryIndex '{' blocks inside sign_KAT512
            let mutable pos = sIdx + marker.Length
            let mutable cur = 0
            let mutable foundStart = -1
            let mutable foundEnd = -1
            while pos < src.Length && foundEnd < 0 do
                if src.[pos] = '{' then
                    let bStart = pos
                    let mutable depth = 1
                    pos <- pos + 1
                    while pos < src.Length && depth > 0 do
                        if src.[pos] = '{' then depth <- depth + 1
                        elif src.[pos] = '}' then depth <- depth - 1
                        pos <- pos + 1
                    if cur = entryIndex then
                        foundStart <- bStart
                        foundEnd <- pos
                    cur <- cur + 1
                else
                    pos <- pos + 1
            if foundStart < 0 || foundEnd < 0 then Error $"Could not find sign_KAT512[{entryIndex}]"
            else
                let block = src.Substring(foundStart, foundEnd - foundStart)
                let extractPoly (field: string) : Result<string, string> =
                    let key = $"\"{field}\":"
                    let kIdx = block.IndexOf(key, StringComparison.Ordinal)
                    if kIdx < 0 then Error $"Missing field '{field}'"
                    else
                        let lb = block.IndexOf('[', kIdx)
                        let rb = block.IndexOf(']', lb)
                        if lb < 0 || rb < 0 then Error $"Malformed list for '{field}'"
                        else Ok (block.Substring(lb + 1, rb - lb - 1).Replace("\n", " ").Replace("\r", " ").Trim())
                match extractPoly "f", extractPoly "g", extractPoly "F", extractPoly "G" with
                | Ok f, Ok g, Ok bigF, Ok bigG -> Ok $"{f}\n{g}\n{bigF}\n{bigG}\n"
                | Error e, _, _, _ | _, Error e, _, _ | _, _, Error e, _ | _, _, _, Error e -> Error e

let private runProcessBoundarySuite (repoRoot: string) : int =
    let mutable passed = 0
    let mutable failed = 0
    let notes = ResizeArray<string>()
    let record (ok: bool) (label: string) (detail: string) =
        if ok then passed <- passed + 1
        else
            failed <- failed + 1
            notes.Add($"FAIL {label}: {detail}")

    match resolveExecutable "clef" [ "/home/hhh/.local/bin/clef"; "/usr/local/bin/clef" ] with
    | None ->
        Console.WriteLine("[FAIL] HelloFHE Increment 6: clef executable not found on PATH.")
        1
    | Some clefBin ->
        let tempDir = Path.Combine(Path.GetTempPath(), $"hellofhe-inc6-val-{Guid.NewGuid():N}")
        Directory.CreateDirectory(tempDir) |> ignore
        try
            let workerBin = Path.Combine(tempDir, "hellofhe-worker")
            let tuiBin = Path.Combine(tempDir, "hellofhe-tui")
            let testBin = Path.Combine(tempDir, "hellofhe-proc6-tests")
            let workerProj = Path.Combine(repoRoot, "HelloFHE.Worker.fidproj")
            let tuiProj = Path.Combine(repoRoot, "HelloFHE.Tui.fidproj")
            let testProj = Path.Combine(repoRoot, "tests/HelloFHE.ProcessBoundaryTests.fidproj")

            // 1. Compile strictly isolated hellofhe-worker, production hellofhe-tui, and isolated test-only hellofhe-proc6-tests
            match runProcess clefBin repoRoot [ "compile"; workerProj; "-o"; workerBin ] 120000 None with
            | Ok r when not r.TimedOut && r.ExitCode = 0 && File.Exists(workerBin) ->
                record true "Compile HelloFHE.Worker.fidproj" "Built standalone hellofhe-worker binary"
            | Ok r -> record false "Compile HelloFHE.Worker.fidproj" $"exit={r.ExitCode} stderr={r.StdErr}"
            | Error e -> record false "Compile HelloFHE.Worker.fidproj" e

            match runProcess clefBin repoRoot [ "compile"; tuiProj; "-o"; tuiBin ] 120000 None with
            | Ok r when not r.TimedOut && r.ExitCode = 0 && File.Exists(tuiBin) ->
                record true "Compile HelloFHE.Tui.fidproj" "Built production interactive hellofhe-tui binary"
            | Ok r -> record false "Compile HelloFHE.Tui.fidproj" $"exit={r.ExitCode} stderr={r.StdErr}"
            | Error e -> record false "Compile HelloFHE.Tui.fidproj" e

            match runProcess clefBin repoRoot [ "compile"; testProj; "-o"; testBin ] 120000 None with
            | Ok r when not r.TimedOut && r.ExitCode = 0 && File.Exists(testBin) ->
                record true "Compile HelloFHE.ProcessBoundaryTests.fidproj" "Built isolated test-only hellofhe-proc6-tests binary"
            | Ok r -> record false "Compile HelloFHE.ProcessBoundaryTests.fidproj" $"exit={r.ExitCode} stderr={r.StdErr}"
            | Error e -> record false "Compile HelloFHE.ProcessBoundaryTests.fidproj" e

            // 2. Positive + Negative ELF symbol isolation gate (FHE-ADL-S03 + B2):
            //    - Positive control: hellofhe-tui MUST match BFV decrypt symbols (proving the nm filter is live!)
            //    - Production isolation: hellofhe-tui MUST have 0 test-only DecryptionReaction oracle symbols
            //    - Worker isolation: hellofhe-worker MUST have 0 BFV decrypt/secret-key/keygen/encrypt symbols
            let isForbiddenBfvSecretSym (line: string) =
                let l = line.ToLowerInvariant()
                l.Contains("decrypt")
                || l.Contains("bfvrnssecretkey")
                || l.Contains("bfvsecretkey")
                || l.Contains("rnskeygen")
                || l.Contains("rnsencrypt")
                || l.Contains("destroyrnssecretkey")

            if File.Exists(workerBin) && File.Exists(tuiBin) && File.Exists(testBin) then
                match runProcess "nm" repoRoot [ "-C"; tuiBin ] 30000 None,
                      runProcess "nm" repoRoot [ "-C"; workerBin ] 30000 None,
                      runProcess "nm" repoRoot [ "-C"; testBin ] 30000 None with
                | Ok rTui, Ok rWrk, Ok rTest when not rTui.TimedOut && rTui.ExitCode = 0 && not rWrk.TimedOut && rWrk.ExitCode = 0 && not rTest.TimedOut && rTest.ExitCode = 0 ->
                    let tuiLines = rTui.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                    let wrkLines = rWrk.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                    let testLines = rTest.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                    let tuiBfvSecretMatches = tuiLines |> Array.filter isForbiddenBfvSecretSym
                    let tuiTestOracleMatches = tuiLines |> Array.filter (fun l -> l.ToLowerInvariant().Contains("decryptionreaction"))
                    let testBinaryOracleMatches = testLines |> Array.filter (fun l -> l.ToLowerInvariant().Contains("decryptionreaction"))
                    let wrkForbidden = wrkLines |> Array.filter isForbiddenBfvSecretSym
                    record (tuiBfvSecretMatches.Length > 0) "ELF filter positive control (hellofhe-tui links client decrypt)" $"tuiMatches={tuiBfvSecretMatches.Length}"
                    record (testBinaryOracleMatches.Length > 0) "ELF oracle filter positive control (hellofhe-proc6-tests links oracle)" $"testOracleMatches={testBinaryOracleMatches.Length}"
                    record (tuiTestOracleMatches.Length = 0) "Production hellofhe-tui has 0 test-only decryption-reaction oracle symbols" $"oracleMatches={tuiTestOracleMatches.Length}"
                    record (wrkForbidden.Length = 0) "Worker ELF zero-decrypt/secret-key linkage" $"workerForbiddenMatches={wrkForbidden.Length}"
                    if tuiBfvSecretMatches.Length > 0 && testBinaryOracleMatches.Length > 0 && tuiTestOracleMatches.Length = 0 && wrkForbidden.Length = 0 then
                        notes.Add($"ELF isolation gate (FHE-ADL-S03): hellofhe-tui positive={tuiBfvSecretMatches.Length} decrypt/secret syms & 0 test-oracle syms (test binary positive={testBinaryOracleMatches.Length}); hellofhe-worker=0 BFV secret/decrypt syms.")
                | _ -> record false "ELF symbol isolation gate" "nm failed on worker, tui, or test binary"

            // 3. Extract TWO DISTINCT oracle-admitted FN-DSA-512 bases (kat512[1] for Client, kat512[6] for Worker)
            let cryptoRoot = Path.GetFullPath(Path.Combine(repoRoot, "../Fidelity.Cryptography"))
            let clientBasisPath = Path.Combine(tempDir, "client-fndsa512.txt")
            let workerBasisPath = Path.Combine(tempDir, "worker-fndsa512.txt")
            let hasDistinctFnDsaBases =
                match extractAdmittedFnDsa512BasisText cryptoRoot 1, extractAdmittedFnDsa512BasisText cryptoRoot 6 with
                | Ok cTxt, Ok wTxt when cTxt <> wTxt ->
                    File.WriteAllText(clientBasisPath, cTxt)
                    File.WriteAllText(workerBasisPath, wTxt)
                    true
                | _ -> false
            record hasDistinctFnDsaBases "Extract two distinct oracle-admitted FN-DSA-512 bases (Client != Worker)" $"hasDistinct={hasDistinctFnDsaBases}"

            if File.Exists(workerBin) && File.Exists(testBin) then
                let suiteArgs =
                    if hasDistinctFnDsaBases then [ workerBin; clientBasisPath; workerBasisPath ]
                    else [ workerBin ]
                match runProcess testBin repoRoot suiteArgs 120000 None with
                | Ok r when not r.TimedOut && r.ExitCode = 0 ->
                    let lines = r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                    let okChecks = lines |> Array.filter (fun l -> l.StartsWith("PROC6:OK:", StringComparison.Ordinal))
                    let failChecks = lines |> Array.filter (fun l -> l.StartsWith("PROC6:FAIL:", StringComparison.Ordinal))
                    let minExpected = if hasDistinctFnDsaBases then 16 else 13
                    record (failChecks.Length = 0 && okChecks.Length >= minExpected) "Isolated two-process Increment 6 test suite" $"ok={okChecks.Length}, fail={failChecks.Length}"
                    if failChecks.Length = 0 then
                        notes.Add($"Isolated Increment 6 test suite: {okChecks.Length}/{okChecks.Length} checks passed (distinct OS PID, out-of-band pinned worker pubkey, 6->42, arbitrary 17/-5/SIMD, wire tamper, replay, stale epoch, wrong keyset, wrong worker key, tampered signed reply, secret-dependent c1 decryption-reaction oracle, distinct Client/Worker FN-DSA-512).")
                | Ok r -> record false "Isolated two-process Increment 6 test suite" $"exit={r.ExitCode} out={r.StdOut} err={r.StdErr}"
                | Error e -> record false "Isolated two-process Increment 6 test suite" e

                // 4. Verify hellofhe-worker --pipe strictly REFUSES missing --client-pub (exit 2, zero TOFU / zero all-zero forgeable key; B1)
                //    AND cleanly shuts down (exit 0) on EOF when given a valid pinned client pubkey bundle!
                match runProcess workerBin repoRoot [ "--pipe" ] 15000 (Some "") with
                | Ok r when not r.TimedOut && r.ExitCode = 2 ->
                    record true "Worker --pipe missing --client-pub fail-closed refusal (exit 2)" "exit=2"
                | Ok r -> record false "Worker --pipe missing --client-pub fail-closed refusal (exit 2)" $"exit={r.ExitCode} err={r.StdErr}"
                | Error e -> record false "Worker --pipe missing --client-pub fail-closed refusal (exit 2)" e

                let pipeClientPub = Path.Combine(tempDir, "pipe-client.pub")
                let pipeBundle = Array.zeroCreate<byte> (16 + 1952)
                // Magic 0x46484550 ("FHEP"), mlLen = 1952, non-zero ML-DSA-65 pubkey bytes, hasFnDsa = 0, fnLen = 0
                pipeBundle.[0] <- 0x50uy; pipeBundle.[1] <- 0x45uy; pipeBundle.[2] <- 0x48uy; pipeBundle.[3] <- 0x46uy
                pipeBundle.[4] <- 0xA0uy; pipeBundle.[5] <- 0x07uy; pipeBundle.[6] <- 0x00uy; pipeBundle.[7] <- 0x00uy
                for idx in 0 .. 1951 do pipeBundle.[8 + idx] <- byte ((idx * 37 + 11) &&& 255)
                File.WriteAllBytes(pipeClientPub, pipeBundle)
                match runProcess workerBin repoRoot [ "--pipe"; "--client-pub"; pipeClientPub ] 15000 (Some "") with
                | Ok r when not r.TimedOut && r.ExitCode = 0 ->
                    record true "Worker --pipe --client-pub clean EOF shutdown" "exit=0"
                | Ok r -> record false "Worker --pipe --client-pub clean EOF shutdown" $"exit={r.ExitCode} err={r.StdErr}"
                | Error e -> record false "Worker --pipe --client-pub clean EOF shutdown" e

                // 5. Verify live headless TUI snapshot with user-supplied packed SIMD input ("6, 17, 42, 99")
                match runProcess tuiBin repoRoot [ "--worker-bin"; workerBin; "--snapshot"; "6, 17, 42, 99" ] 60000 None with
                | Ok r when not r.TimedOut && r.ExitCode = 0 ->
                    let hasHeader = r.StdOut.Contains("HelloFHE Interactive TUI", StringComparison.Ordinal)
                    let hasBareOut = r.StdOut.Contains("6 -> 42  |  17 -> 306  |  42 -> 1806  |  99 -> 9900", StringComparison.Ordinal)
                    let hasZeroPt = r.StdOut.Contains("ZERO plaintext on wire", StringComparison.Ordinal)
                    let hasPq = r.StdOut.Contains("PQ VERIFIED before decrypt", StringComparison.Ordinal)
                    let hasNonId = r.StdOut.Contains("PASS (mask!=0)", StringComparison.Ordinal)
                    record (hasHeader && hasBareOut && hasZeroPt && hasPq && hasNonId) "Interactive TUI live snapshot (6, 17, 42, 99)" $"hdr={hasHeader}, bare={hasBareOut}, zeroPt={hasZeroPt}, pq={hasPq}, nonId={hasNonId}"
                    if hasHeader && hasBareOut then
                        notes.Add("Interactive hellofhe-tui snapshot verified: live encrypted RNS limbs + zero-plaintext wire + bare decrypted outputs (6->42, 17->306, 42->1806, 99->9900).")
                | Ok r -> record false "Interactive TUI live snapshot" $"exit={r.ExitCode} err={r.StdErr}"
                | Error e -> record false "Interactive TUI live snapshot" e
        finally
            try Directory.Delete(tempDir, true) with _ -> ()

        let statusTag = if failed = 0 then "PASS" else "FAIL"
        Console.WriteLine($"[{statusTag}] HelloFHE Increment 6 (Two-Process BAREWire PQ Boundary + Interactive TUI): passed={passed}, failed={failed}")
        for n in notes do
            Console.WriteLine($"  - {n}")
        if failed = 0 then 0 else 1

[<EntryPoint>]
let main (argv: string array) : int =
    let repoRoot = findRepoRoot ()
    let rebind = argv |> Array.exists (fun a -> a = "--rebind-dossier")
    let onlyProc6 = argv |> Array.exists (fun a -> a = "--fhe-process-boundary")
    if onlyProc6 then
        runProcessBoundarySuite repoRoot
    else
        let rc1 = runSuite repoRoot rebind
        let rc2 = runProcessBoundarySuite repoRoot
        if rc1 = 0 && rc2 = 0 then 0 else 1

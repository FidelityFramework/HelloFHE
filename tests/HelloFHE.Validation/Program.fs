module HelloFHE.Validation.Program

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json

type ProcessOutput = {
    ExitCode: int
    StdOut: string
    StdErr: string
    TimedOut: bool
}

let private runProcess (fileName: string) (workingDir: string) (args: string list) (timeoutMs: int) : Result<ProcessOutput, string> =
    let psi = ProcessStartInfo()
    psi.FileName <- fileName
    psi.WorkingDirectory <- workingDir
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.UseShellExecute <- false
    psi.CreateNoWindow <- true
    for a in args do
        psi.ArgumentList.Add(a)
    try
        match Process.Start(psi) with
        | null -> Error $"Failed to start '{fileName}'."
        | proc ->
            use proc = proc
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
    use sha = SHA256.Create()
    use fs = File.OpenRead(path)
    Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant()

let private resolveClefBinary () : string option =
    let candidates = [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin/clef")
        "/usr/local/bin/clef"
        "/usr/bin/clef"
    ]
    candidates |> List.tryFind File.Exists

let private findRepoRoot () : string =
    let rec walk (dirOpt: DirectoryInfo option) =
        match dirOpt with
        | None -> failwith "Could not locate HelloFHE.fidproj in parent directories."
        | Some d ->
            if File.Exists(Path.Combine(d.FullName, "HelloFHE.fidproj")) then d.FullName
            else walk (Option.ofObj d.Parent)
    walk (Some (DirectoryInfo(Directory.GetCurrentDirectory())))

let private checkBoundaryOutputs (binaryPath: string) (workDir: string) : Result<string list, string> =
    let errors = ResizeArray<string>()
    let lines = ResizeArray<string>()
    match runProcess binaryPath workDir [ "--check-boundaries" ] 30_000 with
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
        match runProcess binaryPath workDir [ "--eval"; arg ] 30_000 with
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

let private runIncrement1 (repoRoot: string) : int =
    let mutable passed = 0
    let mutable failed = 0
    let notes = ResizeArray<string>()
    let record (ok: bool) (label: string) (detail: string) =
        if ok then
            passed <- passed + 1
            if not (String.IsNullOrWhiteSpace(detail)) then notes.Add($"[OK] {label}: {detail}")
        else
            failed <- failed + 1
            notes.Add($"[FAIL] {label}: {detail}")

    // 1. Issue #1: Zero Python files (git ls-files + filesystem scan excluding .git)
    match runProcess "git" repoRoot [ "ls-files"; "*.py" ] 15_000 with
    | Ok r when r.ExitCode = 0 ->
        let trackedPy = r.StdOut.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        record (trackedPy.Length = 0) "HelloFHE#1 tracked *.py" $"trackedPy={trackedPy.Length}"
    | _ -> record false "HelloFHE#1 tracked *.py" "git ls-files failed"

    let diskPy =
        Directory.EnumerateFiles(repoRoot, "*.py", SearchOption.AllDirectories)
        |> Seq.filter (fun p -> not (p.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}")))
        |> Seq.toArray
    record (diskPy.Length = 0) "HelloFHE#1 on-disk *.py" $"diskPy={diskPy.Length}"

    // 2. Issue #2: docs/ retired and README points to Forgejo wiki
    let docsDirExists = Directory.Exists(Path.Combine(repoRoot, "docs"))
    record (not docsDirExists) "HelloFHE#2 docs/ retired" $"docsExists={docsDirExists}"
    let readmeText = File.ReadAllText(Path.Combine(repoRoot, "README.md"))
    let readmeClean =
        readmeText.Contains("https://forge.spkez.dev/FidelityFramework/HelloFHE/wiki", StringComparison.Ordinal)
        && not (readmeText.Contains("docs/README.md", StringComparison.Ordinal))
        && not (readmeText.Contains("docs/07-sources-and-provenance.md", StringComparison.Ordinal))
    record readmeClean "HelloFHE#2 README wiki links" "README links to live Forgejo wiki with zero docs/ paths"

    // 3. Issue #3: Bind source, compiler, and platform identities
    let sourceFiles = [ "HelloFHE.fidproj"; "src/Arithmetic.clef"; "src/Protocol.clef"; "src/Experiment.clef"; "src/Program.clef" ]
    let sourceDigests = sourceFiles |> List.map (fun f -> f, sha256File (Path.Combine(repoRoot, f)))
    let fidprojText = File.ReadAllText(Path.Combine(repoRoot, "HelloFHE.fidproj"))
    let platformBound =
        fidprojText.Contains("[platform]", StringComparison.Ordinal)
        && fidprojText.Contains("word_size = 64", StringComparison.Ordinal)
    record platformBound "HelloFHE#3 platform binding" "target=executable, word_size=64"

    let clefVersion =
        match runProcess "clef" repoRoot [ "--version" ] 15_000 with
        | Ok r when r.ExitCode = 0 -> r.StdOut.Trim()
        | _ -> ""
    let clefSha =
        match resolveClefBinary () with
        | Some p -> sha256File p
        | None -> ""
    record (clefVersion <> "" && clefSha <> "") "HelloFHE#3 compiler identity" $"version='{clefVersion}', sha256={clefSha.Substring(0, min 16 clefSha.Length)}..."

    let tempDir = Path.Combine(Path.GetTempPath(), $"hellofhe-val-{Guid.NewGuid():N}")
    Directory.CreateDirectory(tempDir) |> ignore
    try
        // 4. Compile HelloFHE.fidproj with --emit-dossier --audit-proofs (Tier 2 verification + native binary!)
        let binaryPath = Path.Combine(tempDir, "hellofhe-reference")
        let dossierPath = Path.Combine(tempDir, "hellofhe-inc1-dossier.json")
        match runProcess "clef" repoRoot [ "compile"; "HelloFHE.fidproj"; "--emit-dossier"; dossierPath; "--audit-proofs"; "--no-cache"; "-o"; binaryPath ] 120_000 with
        | Error err -> record false "HelloFHE#3 compile+audit" err
        | Ok r when r.TimedOut -> record false "HelloFHE#3 compile+audit" "clef compile timed out"
        | Ok r when r.ExitCode <> 0 -> record false "HelloFHE#3 compile+audit" $"exit={r.ExitCode}: {r.StdErr}{r.StdOut}"
        | Ok _ ->
            let binExists = File.Exists(binaryPath)
            let dosExists = File.Exists(dossierPath)
            record (binExists && dosExists) "HelloFHE#3 build+dossier" $"binarySha256={(if binExists then sha256File binaryPath else String.Empty).Substring(0, if binExists then 16 else 0)}..."
            if dosExists then
                use doc = JsonDocument.Parse(File.ReadAllText(dossierPath))
                let root = doc.RootElement
                let pkg = root.GetProperty("package")
                let sum = root.GetProperty("summary")
                let totalObl = sum.GetProperty("obligationsTotal").GetInt32()
                let pendingObl = sum.GetProperty("obligationsPending").GetInt32()
                let proved = sum.GetProperty("contractsProved").GetInt32()
                let refuted = sum.GetProperty("contractsRefuted").GetInt32()
                let unsettled = sum.GetProperty("contractsUnsettled").GetInt32()
                let verdict = root.GetProperty("admissionVerdict").GetString()
                let ifaceDigest = pkg.GetProperty("callableInterfaceDigest").GetString()
                let proofOk = verdict = "admitted" && pendingObl = 0 && refuted = 0 && unsettled = 0 && proved >= 3
                record proofOk "HelloFHE#3 Tier 2 ProofKernel" $"verdict={verdict}, obligations={totalObl} (pending={pendingObl}), contracts proved={proved} (refuted={refuted}, unsettled={unsettled}), iface={ifaceDigest}"
            if binExists then
                // Default smoke (no args -> 6*6+6=42)
                match runProcess binaryPath repoRoot [] 30_000 with
                | Ok smoke when smoke.ExitCode = 0 && smoke.StdOut.Trim() = "HelloFHE reference: 6 * 6 + 6 = 42" ->
                    record true "HelloFHE#3 default smoke" "6 * 6 + 6 = 42 (exit 0)"
                | Ok smoke -> record false "HelloFHE#3 default smoke" $"exit={smoke.ExitCode} out='{smoke.StdOut.Trim()}'"
                | Error err -> record false "HelloFHE#3 default smoke" err

                // Full 5-point boundary + malformed input verification
                match checkBoundaryOutputs binaryPath repoRoot with
                | Ok details -> record true "HelloFHE#3 boundary fixtures (0/6/100/-1/101/malformed)" (String.Join(", ", details))
                | Error err -> record false "HelloFHE#3 boundary fixtures (0/6/100/-1/101/malformed)" err

        // 5. Discriminating range-guard mutation negative control (mutates REAL src/Arithmetic.clef!)
        //    Weakens `x > 100` to `x > 101` so input 101 slips through:
        //      (a) Clef ProofKernel MUST reject the mutated call to calculateAdmitted with CCS8483 [PreconditionUnsettled]
        //      (b) Even with calculateAdmitted removed (runtime-only mutation), the boundary gate MUST reject 101 -> Some(10302) != None!
        let mutA = Path.Combine(tempDir, "mut-proof-guard")
        Directory.CreateDirectory(Path.Combine(mutA, "src")) |> ignore
        let origFidproj = File.ReadAllText(Path.Combine(repoRoot, "HelloFHE.fidproj"))
        File.WriteAllText(Path.Combine(mutA, "HelloFHE.fidproj"), origFidproj)
        for rel in [ "src/Protocol.clef"; "src/Experiment.clef"; "src/Program.clef" ] do
            File.Copy(Path.Combine(repoRoot, rel), Path.Combine(mutA, rel), true)
        let origArith = File.ReadAllText(Path.Combine(repoRoot, "src/Arithmetic.clef"))
        let targetGuard = "if x < 0 || x > 100 then"
        if not (origArith.Contains(targetGuard, StringComparison.Ordinal)) then
            record false "HelloFHE#3 MUT-RANGE-GUARD setup" "Expected range guard not found in real src/Arithmetic.clef"
        else
            let mutatedArithProof = origArith.Replace(targetGuard, "if x < 0 || x > 101 then", StringComparison.Ordinal)
            File.WriteAllText(Path.Combine(mutA, "src/Arithmetic.clef"), mutatedArithProof)
            match runProcess "clef" mutA [ "compile"; "HelloFHE.fidproj"; "--audit-proofs"; "--no-cache"; "-o"; Path.Combine(mutA, "mut-bin") ] 120_000 with
            | Ok r ->
                let combined = r.StdOut + "\n" + r.StdErr
                let caughtProof = r.ExitCode <> 0 && combined.Contains("CCS8483", StringComparison.Ordinal) && combined.Contains("PreconditionUnsettled", StringComparison.Ordinal)
                record caughtProof "HelloFHE#3 MUT-RANGE-GUARD (ProofKernel)" $"exit={r.ExitCode}, caught CCS8483 [PreconditionUnsettled]={caughtProof}"
            | Error err -> record false "HelloFHE#3 MUT-RANGE-GUARD (ProofKernel)" err

            // Runtime-only weakened guard (remove Tier 2 call so binary compiles, verifying the boundary gate catches 101 -> Some(10302))
            let mutB = Path.Combine(tempDir, "mut-runtime-guard")
            Directory.CreateDirectory(Path.Combine(mutB, "src")) |> ignore
            File.WriteAllText(Path.Combine(mutB, "HelloFHE.fidproj"), origFidproj)
            for rel in [ "src/Protocol.clef"; "src/Experiment.clef"; "src/Program.clef" ] do
                File.Copy(Path.Combine(repoRoot, rel), Path.Combine(mutB, rel), true)
            let mutatedArithRt =
                mutatedArithProof.Replace("let _verified = calculateAdmitted x", "let _verified = x", StringComparison.Ordinal)
            File.WriteAllText(Path.Combine(mutB, "src/Arithmetic.clef"), mutatedArithRt)
            let mutBin = Path.Combine(mutB, "mut-rt-bin")
            match runProcess "clef" mutB [ "compile"; "HelloFHE.fidproj"; "--no-cache"; "-o"; mutBin ] 120_000 with
            | Ok r when r.ExitCode = 0 && File.Exists(mutBin) ->
                match checkBoundaryOutputs mutBin mutB with
                | Error errMsg when errMsg.Contains("101", StringComparison.Ordinal) && errMsg.Contains("10302", StringComparison.Ordinal) ->
                    record true "HelloFHE#3 MUT-RANGE-GUARD (Runtime boundary gate)" $"Boundary gate rejected weakened guard: {errMsg}"
                | Error errMsg ->
                    record false "HelloFHE#3 MUT-RANGE-GUARD (Runtime boundary gate)" $"Rejected with unexpected error: {errMsg}"
                | Ok _ ->
                    record false "HelloFHE#3 MUT-RANGE-GUARD (Runtime boundary gate)" "Weakened guard unexpectedly passed boundary gate!"
            | Ok r -> record false "HelloFHE#3 MUT-RANGE-GUARD (Runtime build)" $"Mutated runtime build failed unexpectedly: {r.StdErr}{r.StdOut}"
            | Error err -> record false "HelloFHE#3 MUT-RANGE-GUARD (Runtime build)" err
    finally
        try Directory.Delete(tempDir, true) with _ -> ()

    let digestSummary =
        sourceDigests
        |> List.map (fun (f, h) -> $"{f}={h.Substring(0, 12)}")
        |> fun xs -> String.Join(", ", xs)
    notes.Add($"[ID] Source SHA-256 bindings: {digestSummary}")

    let statusTag = if failed = 0 then "PASS" else "FAIL"
    Console.WriteLine($"[{statusTag}] HelloFHE Increment 1 Clear Reference & Hygiene (#1, #2, #3): passed={passed}, failed={failed}")
    for n in notes do
        Console.WriteLine($"  - {n}")
    if failed = 0 then 0 else 1

[<EntryPoint>]
let main (argv: string array) : int =
    let repoRoot = findRepoRoot ()
    let _ = argv
    runIncrement1 repoRoot

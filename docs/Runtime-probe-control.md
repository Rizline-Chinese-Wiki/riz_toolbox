# Runtime probe control mailbox

The optional `example.panel` module probe can accept an explicit control request through its private plugin Data storage. The in-game consumer uses `IPluginStorageService` and `IGameplayControlService` on `FrameUpdate`. It does not act until a valid request arrives. Enable the existing probe before starting the game run by putting `{"Enabled":true}` in `<game>/BepInEx/RizToolbox/config/plugin-example.panel/config-runtime-module-proof.json`. This is the existing `IPluginConfiguration` path; it is separate from the mailbox Data directory.

Pause, Resume and Retry use the game controller and pause menu by default. For SetSpeed or synchronized media samples, start the game with `--riztoolbox-playback-rate` and activate the probe before starting a song. Without the flag, advanced playback preparation is unavailable and basic controls skip the playback hook installation.

## Send one request

Use PowerShell 7.2 or newer. Start the sender, then return focus to the game before `DelaySeconds` elapses. A terminal brought to the foreground on the same desktop can still trigger the game's focus pause.

```powershell
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action pause -DelaySeconds 10
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action set-speed -Value 0.75 -DelaySeconds 10
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action resume -DelaySeconds 10
```

`set-speed` requires a positive finite `-Value`. Pause, resume and retry take no value. `-DelaySeconds` is 0–600. `-WaitSeconds` is 1–600 and defaults to 180. After the delay, the sender waits up to `min(WaitSeconds, 60)` seconds for a fresh status, then up to `WaitSeconds` for the matching result. It sends one request and prints the consumer's result JSON unchanged.

## Restart the current song

[Enable the official control probe](../scripts/diagnostics/official-control-probe/README.md) before entering a song. Pause first and wait for the pause menu to accept input. Then send one request using the run ID from the Play receipt.

```powershell
$run = (Get-Content ./official-play-receipt.json -Raw | ConvertFrom-Json).RunId
./scripts/Send-ProbeControl.ps1 -GameDirectory $game -ProbeId probe.r14.official-control -ExpectedRunId $run `
    -Action retry -BeforeStatusPath ./retry-before.json -RequestPath ./retry-wire.json -ReceiptPath ./retry-receipt.json
```

The adapter invokes the captured `NormalModeInLevelController.Retry()` once. A receipt records the return of that call. Confirm the restart by observing a new run for the same chart with advancing game time. Use the new run ID for subsequent commands. If the request times out, check the current run before taking another action.

Steam build 27110683 has no verified single game operation for jumping to an arbitrary chart position. The SDK returns `OperationUnsupported` for Seek, including zero. The probe rejects position requests. The previous Seek verifier remains available for archived traces.

## Inspect slow playback stages from an export

Use the same exported host session to compare the game's run events with work on the game thread. This PowerShell command prints the events in recorded order, including maintenance before the song starts.

```powershell
Get-ChildItem -LiteralPath ./exported-host -Filter 'events-*.jsonl' |
    Sort-Object Name | Get-Content -Encoding utf8 | ConvertFrom-Json |
    Where-Object {
        $_.eventCode -in 'game.run.started', 'game.run.finished' -or
        $_.message -like 'Playback startup*' -or $_.message -like 'Playback first Pause*' -or
        $_.message -like "Slow adapter phase 'playback-maintenance'*"
    } | Select-Object sequence, timestamp, message | Format-List
```

For a startup stage lasting at least 100 ms, `Playback startup detail` reports milliseconds and the number of complete executable-image checks performed on that thread in each step. `Slow adapter phase` reports the enclosing maintenance duration. The two measurements overlap. The elapsed time between publishing a command and receiving its reply is a separate measurement.

`Playback startup V5` counts full publication verifications during the same capture or adoption. Its `nativeCallMs` measures time inside the native verifier, including repeated calls if it reports busy. Managed checks and the sleep between busy retries are outside that timer. Compare elapsed time alongside counts using the same chart and probe switches.

## Mailbox location and contract

For `GameDirectory` `<game>`, the actual directory derived by `ToolboxHost` and `StoragePaths.PluginDirectory` is:

```text
<game>/BepInEx/RizToolbox/plugin-storage/storage/plugin-example.panel/data/runtime-module-proof/
```

The SDK Data logical names are `runtime-module-proof/control-status.json`, `runtime-module-proof/control-request.json`, and `runtime-module-proof/control-result.json`. The separate `sender.lock` file coordinates cooperating terminal senders. The sender refuses to overwrite a prior request unless `control-result.json` matches that prior request's session ID, nonce, and action.

The official probe uses `plugin-probe.r14.official-control` in place of `plugin-example.panel` and retains the same mailbox and locking protocol.

All JSON property names are camel case. `control-status.json` has `schemaVersion: 1`, a fresh per-activation GUID `sessionId` in 32-character `N` form, `updatedUtc`, `active`, `commandsConsumed`, `maxCommands: 32`, and `state` (or null). A usable state contains a positive `controllerGeneration` and nonempty `observedRunId`, along with the control flags. The sender only binds to status no more than 15 seconds old, with up to five seconds of future clock tolerance. It does not switch to a later session or run after publishing its request.

`control-request.json` is at most 4096 UTF-8 bytes. The valueless shape has exactly seven properties:

```json
{"schemaVersion":1,"sessionId":"0123456789abcdef0123456789abcdef","nonce":"fedcba9876543210fedcba9876543210","expectedRunId":"observed-run-id","expectedGeneration":1,"action":"pause","expiresUtc":"2026-11-17T12:00:00.0000000+00:00"}
```

`action` is `pause`, `resume`, `retry`, or `set-speed`. Only `set-speed` carries `value` and `unit` (`"rate"`). It sets `expiresUtc` to `min(WaitSeconds, 120)` seconds after publication. The in-game consumer compares the request's run and generation with the acquired lease, then passes the value and unit to the SDK in an explicit `GameplayControlRequest`.

`control-result.json` carries `schemaVersion`, `sessionId`, `nonce`, `completedUtc`, `action`, `stage` (`validation`, `acquire`, `execute`, or `exception`), and `result`, the consumer's actual `Result<GameplayControlReceipt>` serialized with camel-case property names. Inspect `result.success`, `result.error`, and any receipt. For Pause, Resume and Retry, `Dispatched` means the invocation returned. Confirm the gameplay outcome separately. For SetSpeed, `Confirmed` records the requested multiplier readback.

The sender writes a same-directory temporary file and atomically moves it to the request name while holding `sender.lock`. The probe polls the fixed Data name because external file writes do not publish `PluginStorageChanged` events. If a result does not arrive, the sender reports **Outcome unknown** with the session ID and nonce and never resends. Inspect a later matching result before deciding on another command. A process exit after dispatch but before result publication can leave the outcome unknown; a new activation uses a new session ID so that an old request cannot replay.

# Runtime probe control mailbox

The optional `example.panel` module probe can accept an explicit control request through its private plugin Data storage. The in-game consumer uses `IPluginStorageService` and `IGameplayControlService` on `FrameUpdate`. It does not act until a valid request arrives. Enable the existing probe before starting the game run by putting `{"Enabled":true}` in `<game>/BepInEx/RizToolbox/config/plugin-example.panel/config-runtime-module-proof.json`. This is the existing `IPluginConfiguration` path; it is separate from the mailbox Data directory.

## Send one request

Use PowerShell 7.2 or newer. Start the sender, then return focus to the game before `DelaySeconds` elapses. A terminal brought to the foreground on the same desktop can still trigger the game's focus pause.

```powershell
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action pause -DelaySeconds 10
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action set-speed -Value 0.75 -DelaySeconds 10
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action seek -Value 30 -DelaySeconds 10
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action seek -Value 96.5 -SeekUnit chart-coordinates -DelaySeconds 10
pwsh -NoProfile -File .\scripts\Send-ProbeControl.ps1 -GameDirectory 'C:\Games\Rizline' -Action resume -DelaySeconds 10
```

`-Value` is required for `set-speed` (a positive finite rate multiplier) and `seek` (a finite position). For `seek`, `-SeekUnit` defaults to `game-seconds` and also accepts `chart-coordinates`. `pause` and `resume` take neither parameter. `-DelaySeconds` is 0–600. `-WaitSeconds` is 1–600 and defaults to 180. After the delay, the sender waits up to `min(WaitSeconds, 60)` seconds for a fresh status, then up to `WaitSeconds` for the matching result. It sends one request and prints the consumer's result JSON unchanged.

## Issue and verify one official Seek

When the optional official playback probe is enabled and the observed official song is paused, select its mailbox with `-ProbeId probe.r14.official-control`. Pass the `RunId` from the official Play receipt. `-ExpectedProbeSessionId` and `-ExpectedGeneration` can additionally bind the exact activation and controller generation. `-BeforeStatusPath` saves the status checked immediately before publication. `-RequestPath` saves the exact published request bytes. `-ReceiptPath` saves the exact matching SDK result bytes read from the mailbox. Choose distinct new paths outside the mailbox for all three files.

Build and enable the optional probe before opening the song. [Official control probe setup and event export](../scripts/diagnostics/official-control-probe/README.md)

```powershell
$run = (Get-Content ./official-play-receipt.json -Raw | ConvertFrom-Json).RunId
./scripts/Send-ProbeControl.ps1 -GameDirectory $game -ProbeId probe.r14.official-control -ExpectedRunId $run `
    -Action seek -Value 30 -WaitSeconds 180 -BeforeStatusPath ./seek-before.json `
    -RequestPath ./seek-wire.json -ReceiptPath ./seek-receipt.json
```

Keep the song paused long enough to obtain a playback sample, then export the host diagnostics with `scripts/Export-Diagnostics.ps1`. Verify the matching SDK receipt and actual paused game progress, applied offset, and source media position with the same observed run and chart.

```powershell
python -B ./scripts/diagnostics/verify_official_seek.py --events ./exported-host --before ./seek-before.json `
    --request ./seek-wire.json --receipt ./seek-receipt.json `
    --run $run --chart chart.PastelLines.RekuMochizuki.0.EZ --game-seconds 30
```

`status: verified` exits `0` when the same host and run show a matching Seek command and independent paused readback. `status: refused` exits `2` and reports the numeric SDK error code and message when the exact archived request, pre-command status, SDK execute refusal and host event agree. `status: partial` also exits `2` and identifies missing or contradictory evidence, including a missing receipt after an unknown outcome. A saved request on its own records the bytes prepared for publication. After writing the result, the probe emits a compact `MAILBOX RECEIPT` event containing SHA-256 digests of the exact request and result bytes, with the probe session and nonce. Use the archive files as written by the sender so the hashes are preserved. A complete legacy `MAILBOX RESULT` remains supported. A truncated legacy-only result remains partial. This verifier takes no game action and uses game-seconds because the playback sample exposes actual progress in seconds.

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

`action` is `pause`, `resume`, `set-speed`, or `seek`. For `set-speed`, the sender adds `value` with `unit: "rate"`. For `seek`, it sends `value` with the selected `unit` (`"game-seconds"` or `"chart-coordinates"`). It sets `expiresUtc` to `min(WaitSeconds, 120)` seconds after publication. The in-game consumer compares the request's run and generation with the acquired lease, then passes the value and unit to the SDK in an explicit `GameplayControlRequest`.

`control-result.json` carries `schemaVersion`, `sessionId`, `nonce`, `completedUtc`, `action`, `stage` (`validation`, `acquire`, `execute`, or `exception`), and `result`, the consumer's actual `Result<GameplayControlReceipt>` serialized with camel-case property names. Inspect `result.success`, `result.error`, and any receipt. A Pause or Resume `Dispatched` receipt means the invocation returned; it is not a confirmed gameplay or submission result. A SetSpeed or Seek `Confirmed` state refers to the prepared value and unit readback, not independent clock or result behavior.

The sender writes a same-directory temporary file and atomically moves it to the request name while holding `sender.lock`. The probe polls the fixed Data name because external file writes do not publish `PluginStorageChanged` events. If a result does not arrive, the sender reports **Outcome unknown** with the session ID and nonce and never resends. Inspect a later matching result before deciding on another command. A process exit after dispatch but before result publication can leave the outcome unknown; a new activation uses a new session ID so that an old request cannot replay.

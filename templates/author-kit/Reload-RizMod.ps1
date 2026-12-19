#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$PluginId,
    [Parameter(Mandatory)][string]$SessionId,
    [Parameter(Mandatory)][ValidateSet('enable','disable','reload')][string]$Action
)
$ErrorActionPreference='Stop'
$reply=& "$PSScriptRoot/Send-HostCommand.ps1" -GameDirectory $GameDirectory -PluginId $PluginId -Action $Action `
    -ExpectedSessionId $SessionId -WaitSeconds 20 -AwaitActivation:($Action -eq 'enable')
if ($reply.Receipt.sessionId -cne $SessionId) {throw 'Unexpected session in command receipt.'}
if (!$reply.Succeeded) {
    [Console]::Error.WriteLine("Host $Action returned $($reply.Outcome). $($reply.Message)")
    if ($reply.Outcome -ceq 'rejected') { exit 23 }
    exit 1
}

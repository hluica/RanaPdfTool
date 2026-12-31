#Requires -Version 7.0
<#
.SYNOPSIS
    Batch-merges every direct subdirectory of -Source into -Target with RanaPdfTool.

.DESCRIPTION
    Works on Windows, macOS and Linux with PowerShell 7 (pwsh) or later.
    Each direct subdirectory is passed to the platform-specific RanaPdfTool executable
    (RanaPdfTool.exe on Windows, RanaPdfTool elsewhere) with the fixed argument list:
        merge --source <folder> --destination <target> --resize
    Symbolic links and junctions (ReparsePoint) among the direct subdirectories are skipped
    with a warning. A non-zero exit code from a child invocation marks that folder as failed
    and the remaining folders are still processed.

.PARAMETER Source
    Existing source directory. Defaults to the current directory ('.').

.PARAMETER Target
    Required target directory. Created when it does not exist; if it exists it must be a directory.

.EXAMPLE
    pwsh ./Merge-Pdf.ps1 -Source ./books -Target ./out

.EXAMPLE
    . ./Merge-Pdf.ps1
    $result = Merge-Pdf -Source ./books -Target ./out
    $result.FailedItems
#>
[CmdletBinding()]
param(
    $Source = '.',

    $Target
)

class MergePdfScriptException : System.Exception {
    [int]$ExitCode

    MergePdfScriptException([string]$message, [int]$exitCode) : base($message) {
        $this.ExitCode = $exitCode
    }
}

function Get-RanaPdfToolPath {
    $toolName = if ($IsWindows) { 'RanaPdfTool.exe' } else { 'RanaPdfTool' }
    $command = Get-Command -Name $toolName -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $command) {
        throw [MergePdfScriptException]::new(
            "Unable to find '$toolName' on PATH. Install RanaPdfTool as a .NET global tool or add it to PATH.",
            1)
    }
    return $command.Source
}

function Merge-Pdf {
    [CmdletBinding()]
    param(
        $Source = '.',

        $Target
    )

    if ($Source -isnot [string] -or [string]::IsNullOrWhiteSpace($Source)) {
        throw [MergePdfScriptException]::new("The -Source parameter must be a non-empty directory path.", 2)
    }
    if ($Target -isnot [string] -or [string]::IsNullOrWhiteSpace($Target)) {
        throw [MergePdfScriptException]::new("The -Target parameter is required and must be a non-empty directory path.", 2)
    }

    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw [MergePdfScriptException]::new("Source directory not found or not a directory: '$Source'", 2)
    }
    $absSource = (Resolve-Path -LiteralPath $Source).ProviderPath

    if (Test-Path -LiteralPath $Target) {
        if (-not (Test-Path -LiteralPath $Target -PathType Container)) {
            throw [MergePdfScriptException]::new("Target path exists and is not a directory: '$Target'", 2)
        }
    }
    else {
        try {
            $null = New-Item -Path $Target -ItemType Directory -ErrorAction Stop
        }
        catch {
            throw [MergePdfScriptException]::new("Failed to create target directory '$Target': $($_.Exception.Message)", 1)
        }
    }
    $absTarget = (Resolve-Path -LiteralPath $Target).ProviderPath

    $exe = Get-RanaPdfToolPath

    try {
        $directories = @(Get-ChildItem -LiteralPath $absSource -Directory -ErrorAction Stop)
    }
    catch {
        throw [MergePdfScriptException]::new("Failed to enumerate source directory '$absSource': $($_.Exception.Message)", 1)
    }

    $folders = [System.Collections.Generic.List[System.IO.DirectoryInfo]]::new()
    foreach ($directory in $directories) {
        $isLink = (-not [string]::IsNullOrEmpty($directory.LinkTarget)) -or
            (($directory.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)
        if ($isLink) {
            Write-Warning ("[WARNING] Skipped symbolic link or junction directory '{0}'." -f $directory.FullName)
            continue
        }
        $folders.Add($directory)
    }

    $failures = [System.Collections.Generic.List[object]]::new()
    $total = $folders.Count
    $processing = 0

    if ($total -eq 0) {
        Write-Warning ("[WARNING] No subdirectories to process in '{0}'." -f $absSource)
    }

    foreach ($folder in $folders) {
        $processing++
        Write-Host ''
        Write-Host ("[{0}/{1}] {2}" -f $processing, $total, $folder.Name)
        Write-Host ''

        # Pass the arguments as an array; never build a quoted command line by hand.
        $arguments = @('merge', '--source', $folder.FullName, '--destination', $absTarget, '--resize')
        # Out-Host keeps the child's stdout/stderr visible and keeps it out of the function's return value.
        & $exe @arguments | Out-Host
        $exitCode = $LASTEXITCODE

        if ($exitCode -ne 0) {
            $failures.Add([pscustomobject]@{
                    Index    = $processing
                    Name     = $folder.Name
                    Path     = $folder.FullName
                    ExitCode = $exitCode
                })
        }
    }

    $failedCount = $failures.Count
    if ($failedCount -gt 0) {
        Write-Warning ("[WARNING] {0} of {1} folder(s) failed to process." -f $failedCount, $total)
    }

    $status = if ($failedCount -eq 0) { 'Success' } else { 'Failed' }
    $overallExitCode = if ($failedCount -eq 0) { 0 } else { 1 }
    return [pscustomobject]@{
        Status      = $status
        Succeeded   = ($failedCount -eq 0)
        ExitCode    = $overallExitCode
        Total       = $total
        SucceededCount = ($total - $failedCount)
        FailedCount = $failedCount
        FailedItems = @($failures.ToArray())
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try {
        $result = Merge-Pdf -Source $Source -Target $Target
        if ($result.FailedCount -gt 0) {
            Write-Host ''
            $result.FailedItems |
                Format-Table -Property Index, Name, Path, ExitCode -AutoSize |
                Out-String |
                Write-Host
        }
        exit $result.ExitCode
    }
    catch [MergePdfScriptException] {
        Write-Error -Message $_.Exception.Message -ErrorAction Continue
        exit $_.Exception.ExitCode
    }
    catch {
        Write-Error -Message $_.Exception.Message -ErrorAction Continue
        exit 1
    }
}

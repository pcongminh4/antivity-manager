<#
.SYNOPSIS
    Zero-secret metadata inventory & diff collector for Phase 2 (E1-E8) Antigravity storage investigation.
.DESCRIPTION
    Captures ONLY non-secret metadata:
      - File paths, sizes, UTC last-write timestamps, and SHA-256 hashes (never file contents)
      - Windows Credential Manager target names, types, persist flags, and blob sizes (never credential blobs/values)
      - Antigravity executable versions and running process names (never command-line tokens)
    Designed to be run inside a dedicated Windows test user account (e.g., agy-test) for E1-E8.
.EXAMPLE
    .\Collect-StorageInventory.ps1 -Label E1 -OutDir C:\temp\agy-phase2
    .\Collect-StorageInventory.ps1 -CompareBefore C:\temp\agy-phase2\E1.json -CompareAfter C:\temp\agy-phase2\E2.json
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$Label,

    [Parameter(Mandatory = $false)]
    [string]$OutDir = "$env:TEMP\agy-phase2-inventory",

    [Parameter(Mandatory = $false)]
    [string]$CompareBefore,

    [Parameter(Mandatory = $false)]
    [string]$CompareAfter
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Native Win32 CredEnumerateW wrapper that returns ONLY metadata (never CredentialBlob bytes).
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class CredMetadataInspector {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("Advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredEnumerateW(string filter, uint flag, out uint count, out IntPtr pCredentials);

    [DllImport("Advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    public sealed class CredMetadata {
        public string TargetName { get; set; }
        public uint Type { get; set; }
        public uint Persist { get; set; }
        public uint BlobSize { get; set; }
        public string LastWrittenUtc { get; set; }
        public bool HasUserName { get; set; }
    }

    public static List<CredMetadata> ListAntigravityMetadata() {
        var results = new List<CredMetadata>();
        uint count;
        IntPtr pCreds;
        if (!CredEnumerateW(null, 0, out count, out pCreds)) {
            return results;
        }
        try {
            int ptrSize = IntPtr.Size;
            for (int i = 0; i < count; i++) {
                IntPtr pCred = Marshal.ReadIntPtr(pCreds, i * ptrSize);
                var c = Marshal.PtrToStructure<CREDENTIAL>(pCred);
                if (c.TargetName != null && (
                    c.TargetName.IndexOf("antigravity", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.TargetName.IndexOf("gemini", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.TargetName.IndexOf("codeium", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.TargetName.IndexOf("agy", StringComparison.OrdinalIgnoreCase) >= 0)) {
                    long ft = (((long)c.LastWritten.dwHighDateTime) << 32) | (uint)c.LastWritten.dwLowDateTime;
                    results.Add(new CredMetadata {
                        TargetName = c.TargetName,
                        Type = c.Type,
                        Persist = c.Persist,
                        BlobSize = c.CredentialBlobSize,
                        LastWrittenUtc = ft > 0 ? DateTime.FromFileTimeUtc(ft).ToString("o") : "",
                        HasUserName = !string.IsNullOrEmpty(c.UserName)
                    });
                }
            }
        } finally {
            CredFree(pCreds);
        }
        return results;
    }
}
"@

function Get-DirectoryMetadata {
    param([string]$RootPath, [string]$Alias)
    $items = @()
    if (-not (Test-Path $RootPath)) { return $items }
    # Skip high-churn cache/log folders to keep metadata focused on state files
    $excludePattern = '\\(Cache|Code Cache|GPUCache|DawnGraphiteCache|DawnWebGPUCache|CachedData|logs|Crashpad|Service Worker)\\'
    Get-ChildItem -Path $RootPath -File -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
        if ($_.FullName -match $excludePattern) { return }
        $rel = $_.FullName.Substring($RootPath.Length).TrimStart('\')
        $hash = "UNREADABLE_OR_LOCKED"
        try {
            $hash = (Get-FileHash -Path $_.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
        } catch {}
        $items += [PSCustomObject]@{
            Scope          = $Alias
            RelativePath   = $rel
            SizeBytes      = $_.Length
            LastWriteUtc   = $_.LastWriteTimeUtc.ToString("o")
            Sha256         = $hash
        }
    }
    return $items
}

if ($CompareBefore -and $CompareAfter) {
    $a = Get-Content $CompareBefore -Raw | ConvertFrom-Json
    $b = Get-Content $CompareAfter -Raw | ConvertFrom-Json

    Write-Host "=== Diff: $($a.Label) -> $($b.Label) ==="
    $mapA = @{}; foreach ($f in $a.Files) { $mapA["$($f.Scope)::$($f.RelativePath)"] = $f }
    $mapB = @{}; foreach ($f in $b.Files) { $mapB["$($f.Scope)::$($f.RelativePath)"] = $f }

    Write-Host "`n-- Added Files --"
    foreach ($k in ($mapB.Keys | Sort-Object)) {
        if (-not $mapA.ContainsKey($k)) { Write-Host "+ $k ($($mapB[$k].SizeBytes) bytes)" }
    }
    Write-Host "`n-- Removed Files --"
    foreach ($k in ($mapA.Keys | Sort-Object)) {
        if (-not $mapB.ContainsKey($k)) { Write-Host "- $k" }
    }
    Write-Host "`n-- Modified Files (SHA-256 changed) --"
    foreach ($k in ($mapB.Keys | Sort-Object)) {
        if ($mapA.ContainsKey($k) -and $mapA[$k].Sha256 -ne $mapB[$k].Sha256) {
            Write-Host "~ $k ($($mapA[$k].SizeBytes) -> $($mapB[$k].SizeBytes) bytes)"
        }
    }

    Write-Host "`n-- Credential Manager Metadata Diff (Targets/Sizes Only) --"
    $credA = @{}; foreach ($c in $a.Credentials) { $credA[$c.TargetName] = $c }
    $credB = @{}; foreach ($c in $b.Credentials) { $credB[$c.TargetName] = $c }
    foreach ($k in (($credA.Keys + $credB.Keys) | Sort-Object -Unique)) {
        if (-not $credA.ContainsKey($k)) {
            Write-Host "+ CRED: $k (Size=$($credB[$k].BlobSize), Persist=$($credB[$k].Persist))"
        } elseif (-not $credB.ContainsKey($k)) {
            Write-Host "- CRED: $k"
        } elseif ($credA[$k].BlobSize -ne $credB[$k].BlobSize -or $credA[$k].LastWrittenUtc -ne $credB[$k].LastWrittenUtc) {
            Write-Host "~ CRED: $k (Size=$($credA[$k].BlobSize)->$($credB[$k].BlobSize), Written=$($credA[$k].LastWrittenUtc)->$($credB[$k].LastWrittenUtc))"
        }
    }
    exit 0
}

if (-not $Label) {
    throw "Provide -Label (e.g. E1) to capture an inventory, or -CompareBefore and -CompareAfter to diff."
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$roots = @(
    @{ Path = "$env:APPDATA\Antigravity IDE"; Alias = "APPDATA_AntigravityIDE" },
    @{ Path = "$env:APPDATA\Antigravity"; Alias = "APPDATA_Antigravity" },
    @{ Path = "$env:LOCALAPPDATA\Antigravity IDE"; Alias = "LOCALAPPDATA_AntigravityIDE" },
    @{ Path = "$env:LOCALAPPDATA\Antigravity"; Alias = "LOCALAPPDATA_Antigravity" },
    @{ Path = "$env:USERPROFILE\.gemini\antigravity"; Alias = "HOME_DotGeminiAntigravity" },
    @{ Path = "$env:USERPROFILE\.antigravity"; Alias = "HOME_DotAntigravity" }
)

$allFiles = @()
foreach ($r in $roots) {
    $allFiles += Get-DirectoryMetadata -RootPath $r.Path -Alias $r.Alias
}

$creds = [CredMetadataInspector]::ListAntigravityMetadata()

$snapshot = [PSCustomObject]@{
    Label            = $Label
    CapturedUtc      = (Get-Date).ToUniversalTime().ToString("o")
    WindowsVersion   = [System.Environment]::OSVersion.VersionString
    FileCount        = $allFiles.Count
    CredentialCount  = $creds.Count
    Credentials      = $creds
    Files            = $allFiles
}

$outFile = Join-Path $OutDir "$Label.json"
$snapshot | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 $outFile
Write-Host "Saved zero-secret inventory to: $outFile (Files: $($allFiles.Count), Matching Credential Targets: $($creds.Count))"

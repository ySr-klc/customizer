# Signs every .exe and .dll in a folder with the "LocalDevCert" code-signing certificate
# (Cert:\CurrentUser\My). Files already validly signed by someone else (e.g. Microsoft's
# own DLLs) are left alone so their real signature is kept.
param([Parameter(Mandatory)][string]$Folder)

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq "CN=LocalDevCert" -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    Write-Warning "LocalDevCert not found in Cert:\CurrentUser\My - files were not signed."
    exit 0
}

$files = Get-ChildItem -LiteralPath $Folder -Recurse -File | Where-Object { $_.Extension -in ".exe", ".dll" }
foreach ($f in $files) {
    $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
    if ($sig.Status -eq "Valid" -and $sig.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
        Write-Output "skip (already signed by $($sig.SignerCertificate.Subject)): $($f.Name)"
        continue
    }
    $r = Set-AuthenticodeSignature -LiteralPath $f.FullName -Certificate $cert -HashAlgorithm SHA256
    Write-Output "signed ($($r.Status)): $($f.Name)"
}

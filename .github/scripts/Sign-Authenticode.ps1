[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string] $FilePath
)

$ErrorActionPreference = 'Stop'

try {
    if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
        throw "File to sign was not found: $FilePath"
    }

    $signToolPath = $env:LUMENOX_SIGNTOOL_PATH
    $certificatePath = $env:LUMENOX_SIGNING_CERT_PATH
    $certificatePassword = $env:WINDOWS_SIGNING_CERT_PASSWORD

    if ([string]::IsNullOrWhiteSpace($signToolPath) -or
        [string]::IsNullOrWhiteSpace($certificatePath) -or
        [string]::IsNullOrWhiteSpace($certificatePassword)) {
        throw 'The code-signing certificate or SignTool configuration is missing.'
    }

    & $signToolPath sign /fd SHA256 /tr https://timestamp.digicert.com /td SHA256 /f $certificatePath /p $certificatePassword $FilePath
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    & $signToolPath verify /pa /all /v $FilePath
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    exit 0
} catch {
    Write-Error $_
    exit 1
}

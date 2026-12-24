$ErrorActionPreference = 'Stop'
$dotnet = Join-Path $env:LOCALAPPDATA 'SmartScreenLock-Dev\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet.exe).Source }
Push-Location -LiteralPath $PSScriptRoot
try {
    & $dotnet publish src/SmartScreenLock.App/SmartScreenLock.App.csproj `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
    $output = Join-Path $PSScriptRoot 'publish\win-x64'
    [void][IO.Directory]::CreateDirectory($output)
    $exe = Join-Path $output 'SmartScreenLock.exe'
    Copy-Item -LiteralPath 'src\SmartScreenLock.App\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\SmartScreenLock.App.exe' -Destination $exe
    $flag = Join-Path $output 'portable.flag'
    if (-not (Test-Path -LiteralPath $flag)) { New-Item -Path $flag -ItemType File | Out-Null }
    Get-Item -LiteralPath $exe | Select-Object FullName, Length
}
finally { Pop-Location }

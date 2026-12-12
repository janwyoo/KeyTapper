$ErrorActionPreference = 'Stop'

dotnet publish "$PSScriptRoot\KeyTapper.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:DebugType=none `
    -o "$PSScriptRoot\dist"

Write-Host ""
Write-Host "输出: $PSScriptRoot\dist\KeyTapper.exe"

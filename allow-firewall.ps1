$ErrorActionPreference = "Stop"
$javaExe = Get-ChildItem -Path (Join-Path $PSScriptRoot "semeru-jdk8-openj9") -Recurse -Filter "java.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -like "*\bin\java.exe" } | Select-Object -First 1 -ExpandProperty FullName

if (-not $javaExe) {
    Write-Host "[失败] 未找到 semeru-jdk8-openj9 目录下的 java.exe" -ForegroundColor Red
    $null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
    exit 1
}

$ruleName = "OpenJ9 Dev Panel Java"
netsh advfirewall firewall delete rule name="$ruleName" | Out-Null
netsh advfirewall firewall delete rule name="Macherll OpenJ9 Java" | Out-Null
netsh advfirewall firewall add rule name="$ruleName" dir=in action=allow program="$javaExe" enable=yes profile=any
if ($LASTEXITCODE -eq 0) {
    Write-Host "`n[成功] 已为以下 OpenJ9 Java 添加 Windows 防火墙入站放行规则：" -ForegroundColor Green
    Write-Host "  $javaExe" -ForegroundColor White
    Write-Host "现在无需重启服务，前端直接刷新页面即可访问。" -ForegroundColor Cyan
} else {
    Write-Host "`n[失败] 添加规则失败，请右键以管理员身份运行。" -ForegroundColor Red
}
Write-Host "`n按任意键关闭窗口..." -ForegroundColor DarkGray
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")

<#
.SYNOPSIS
    Macherll 多服务低内存启动管理工具 (IBM Semeru OpenJ9 JDK 8 + 共享类缓存 -Xshareclasses)

.EXAMPLE
    .\tools\macherll-dev.ps1 start order storage oms
    .\tools\macherll-dev.ps1 start api
    .\tools\macherll-dev.ps1 status
    .\tools\macherll-dev.ps1 logs order -Follow
    .\tools\macherll-dev.ps1 stop order
    .\tools\macherll-dev.ps1 stop all
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet("start", "stop", "restart", "status", "logs", "cache", "cache-clear", "list", "help")]
    [string]$Action = "help",

    [Parameter(Position = 1, ValueFromRemainingArguments = $true)]
    [string[]]$Targets = @(),

    [string]$Workspace = "",
    [string]$Profile = "dev",
    [string]$Xmx = "",
    [switch]$Lazy,
    [switch]$NoLazy,
    [switch]$Rebuild,
    [switch]$RefreshCp,
    [switch]$Force,
    [int]$Tail = 60,
    [switch]$Follow
)

$ErrorActionPreference = "Stop"

# ================== 基础路径配置 (支持便携发给他人) ==================
$ToolsDir      = $PSScriptRoot
$ConfigFile    = Join-Path $ToolsDir "panel.cfg"

# 1. 优先使用 -Workspace 参数 -> 其次读取 panel.cfg -> 最后默认上级目录
if ($Workspace -and (Test-Path $Workspace)) {
    $WorkspaceRoot = (Resolve-Path $Workspace).Path
} else {
    $cfgWs = $null
    if (Test-Path $ConfigFile) {
        $m = Select-String -Path $ConfigFile -Pattern "^Workspace=(.+)$" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($m) { $cfgWs = $m.Matches[0].Groups[1].Value.Trim() }
    }
    if ($cfgWs -and (Test-Path $cfgWs)) {
        $WorkspaceRoot = (Resolve-Path $cfgWs).Path
    } else {
        $WorkspaceRoot = Split-Path -Parent $ToolsDir
    }
}

$RuntimeDir    = Join-Path $ToolsDir ".runtime"
$LogsDir       = Join-Path $RuntimeDir "logs"
$PidsDir       = Join-Path $RuntimeDir "pids"
$CpDir         = Join-Path $RuntimeDir "cp"
$TmpDir        = Join-Path $RuntimeDir "tmp"
$CacheDir      = Join-Path $ToolsDir ".openj9-cache"
$CacheName     = "macherll"
$LogbackFile   = Join-Path $RuntimeDir "logback-console.xml"

$OpenJ9Java = Get-ChildItem -Path (Join-Path $ToolsDir "semeru-jdk8-openj9") -Recurse -Filter "java.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -like "*\bin\java.exe" } | Select-Object -First 1 -ExpandProperty FullName

if (-not $OpenJ9Java -or -not (Test-Path $OpenJ9Java)) {
    throw "未找到 OpenJ9 JDK 8 (semeru-jdk8-openj9\...\bin\java.exe)，请确认已完整拷贝整个文件夹"
}

# 自动探测本机 Maven (兼容不同同事电脑环境)
$MavenCmd = $null
$mvnInPath = Get-Command mvn.cmd -ErrorAction SilentlyContinue
if ($mvnInPath) { $MavenCmd = $mvnInPath.Source }
if (-not $MavenCmd) {
    $candidates = @(
        "C:\apache-maven-3.6.0\bin\mvn.cmd",
        "C:\apache-maven-3.6.3\bin\mvn.cmd",
        "C:\apache-maven-3.8.8\bin\mvn.cmd",
        "C:\apache-maven-3.9.6\bin\mvn.cmd"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { $MavenCmd = $c; break } }
}
if (-not $MavenCmd) {
    $found = Get-ChildItem -Path "C:\","D:\" -Directory -Filter "*maven*" -ErrorAction SilentlyContinue |
        ForEach-Object { Join-Path $_.FullName "bin\mvn.cmd" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($found) { $MavenCmd = $found }
}
if (-not $MavenCmd) {
    $MavenCmd = Get-ChildItem "C:\Program Files\JetBrains\*","$env:LOCALAPPDATA\Programs\*" -Recurse -Depth 5 -Filter "mvn.cmd" -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}

# 编译用 JDK (优先本机 JAVA_HOME 或系统 JDK8，否则直接用内置 OpenJ9 JDK8)
$BuildJavaHome = $null
if ($env:JAVA_HOME -and (Test-Path (Join-Path $env:JAVA_HOME "bin\javac.exe"))) {
    $BuildJavaHome = $env:JAVA_HOME
} elseif (Test-Path "C:\Java\jdk1.8.0_201\bin\javac.exe") {
    $BuildJavaHome = "C:\Java\jdk1.8.0_201"
} else {
    $sysJdk = Get-ChildItem "C:\Java\jdk1.8*","C:\Program Files\Java\jdk1.8*" -Directory -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    if ($sysJdk -and (Test-Path (Join-Path $sysJdk "bin\javac.exe"))) {
        $BuildJavaHome = $sysJdk
    } else {
        $BuildJavaHome = Split-Path -Parent (Split-Path -Parent $OpenJ9Java)
    }
}

foreach ($d in @($RuntimeDir, $LogsDir, $PidsDir, $CpDir, $TmpDir, $CacheDir)) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
}

$logbackXml = @'
<?xml version="1.0" encoding="UTF-8"?>
<configuration>
    <appender name="CONSOLE" class="ch.qos.logback.core.ConsoleAppender">
        <encoder>
            <pattern>%d{HH:mm:ss.SSS} %-5level [%thread] %logger{36} - %msg%n</pattern>
            <charset>UTF-8</charset>
        </encoder>
    </appender>
    <logger name="springfox" level="ERROR" />
    <root level="INFO">
        <appender-ref ref="CONSOLE" />
    </root>
</configuration>
'@
[System.IO.File]::WriteAllText($LogbackFile, $logbackXml, (New-Object System.Text.UTF8Encoding($false)))

# ================== 服务注册表 ==================
$Services = [ordered]@{
    oms      = @{ Dir = "borurio-oms-api";         Main = "vboot.Application";        Port = 9090; Xmx = "384m"; Desc = "OMS 接口" }
    wms      = @{ Dir = "borurio-wms-api";         Main = "vboot.Application";        Port = 9091; Xmx = "384m"; Desc = "WMS 接口" }
    order    = @{ Dir = "borurio-order-server";    Main = "vboot.OrderApplication";   Port = 9092; Xmx = "384m"; Desc = "订单服务" }
    storage  = @{ Dir = "borurio-storage-server";  Main = "vboot.StorageApplication"; Port = 9093; Xmx = "384m"; Desc = "仓储服务" }
    cronjob  = @{ Dir = "borurio-cronjob-server";  Main = "vboot.CronJobApplication"; Port = 9094; Xmx = "384m"; Desc = "定时任务" }
    platform = @{ Dir = "borurio-platform-server"; Main = "vboot.PlatformApplication";Port = 9095; Xmx = "512m"; Desc = "平台对接(含HanLP)" }
    tms      = @{ Dir = "borurio-tms-api";         Main = "vboot.Application";        Port = 9096; Xmx = "384m"; Desc = "TMS 接口" }
    erp      = @{ Dir = "borurio-erp-api";         Main = "vboot.Application";        Port = 8080; Xmx = "384m"; Desc = "ERP 接口" }
    erpcron  = @{ Dir = "borurio-erp-cron";        Main = "vboot.Application";        Port = 8081; Xmx = "384m"; Desc = "ERP 定时任务" }
    pos      = @{ Dir = "borurio-pos-server";      Main = "vboot.Application";        Port = 9999; Xmx = "384m"; Desc = "POS 服务" }
}

$Groups = @{
    api = @("oms", "wms", "order", "storage", "platform", "tms")
    all = @($Services.Keys)
}

function Resolve-Targets([string[]]$InputTargets) {
    $result = New-Object System.Collections.Generic.List[string]
    foreach ($t in $InputTargets) {
        $k = $t.Trim().ToLower()
        if ($Groups.ContainsKey($k)) {
            foreach ($m in $Groups[$k]) {
                if (-not $result.Contains($m)) { $result.Add($m) }
            }
        } elseif ($Services.Contains($k)) {
            if (-not $result.Contains($k)) { $result.Add($k) }
        } else {
            # 允许传完整目录名
            $matched = $Services.Keys | Where-Object { $Services[$_].Dir.ToLower() -eq $k } | Select-Object -First 1
            if ($matched) {
                if (-not $result.Contains($matched)) { $result.Add($matched) }
            } else {
                throw "未知服务名: '$t'。可用别名: $($Services.Keys -join ', ') 或分组: api, all"
            }
        }
    }
    return $result
}

function Get-ServicePid([string]$Alias) {
    $pidFile = Join-Path $PidsDir "$Alias.pid"
    if (-not (Test-Path $pidFile)) { return $null }
    $raw = (Get-Content $pidFile -ErrorAction SilentlyContinue | Select-Object -First 1)
    if (-not $raw -or $raw -notmatch '^\d+$') { return $null }
    $procId = [int]$raw
    $proc = Get-Process -Id $procId -ErrorAction SilentlyContinue
    if ($proc -and $proc.ProcessName -like "java*") {
        return $proc
    }
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
    return $null
}

function Test-PortInUse([int]$Port) {
    $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($conn) { return $conn.OwningProcess }
    return $null
}

function Build-PathingJar([string]$JarPath, [string[]]$Entries) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem

    $uris = New-Object System.Collections.Generic.List[string]
    foreach ($e in $Entries) {
        if (-not $e -or -not (Test-Path $e)) { continue }
        $full = (Resolve-Path $e).Path
        $isDir = (Get-Item $full).PSIsContainer
        if ($isDir -and -not $full.EndsWith("\")) { $full += "\" }
        $uri = ([System.Uri]$full).AbsoluteUri
        $uris.Add($uri)
    }

    # 按 JAR Manifest 规范折行 (每行 <= 70 字节, 续行前加单个空格)
    $cpLine = "Class-Path: " + ($uris -join " ")
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("Manifest-Version: 1.0`r`n")
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $idx = 0
    $first = $true
    while ($idx -lt $cpLine.Length) {
        $limit = if ($first) { 70 } else { 69 }
        $take = [Math]::Min($limit, $cpLine.Length - $idx)
        # 避免截断多字节字符导致超 70 字节
        while ($take -gt 1 -and $utf8.GetByteCount($cpLine.Substring($idx, $take)) -gt $limit) {
            $take--
        }
        if (-not $first) { [void]$sb.Append(" ") }
        [void]$sb.Append($cpLine.Substring($idx, $take))
        [void]$sb.Append("`r`n")
        $idx += $take
        $first = $false
    }
    [void]$sb.Append("`r`n")

    if (Test-Path $JarPath) { Remove-Item $JarPath -Force }
    $fs = [System.IO.File]::Open($JarPath, [System.IO.FileMode]::Create)
    try {
        $zip = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            $entry = $zip.CreateEntry("META-INF/MANIFEST.MF")
            $sw = New-Object System.IO.StreamWriter($entry.Open(), $utf8)
            try { $sw.Write($sb.ToString()) } finally { $sw.Dispose() }
        } finally {
            $zip.Dispose()
        }
    } finally {
        $fs.Dispose()
    }
}

function Ensure-ClasspathJar([string]$Alias) {
    $svc = $Services[$Alias]
    $projDir = Join-Path $WorkspaceRoot $svc.Dir
    if (-not (Test-Path $projDir)) {
        throw "[$Alias] 当前工作区中未找到项目目录: $projDir"
    }
    $pathingJar = Join-Path $CpDir "$Alias-cp.jar"
    $rawCpFile  = Join-Path $CpDir "$Alias-raw.cp"
    $wsStamp    = Join-Path $CpDir "$Alias.ws"

    $wsChanged = $true
    if (Test-Path $wsStamp) {
        $prevWs = (Get-Content $wsStamp -Raw -ErrorAction SilentlyContinue).Trim()
        if ($prevWs -eq $projDir) { $wsChanged = $false }
    }

    $webClasses  = Join-Path $projDir "vboot-web\target\classes"
    $appClasses  = Join-Path $projDir "vboot-app\target\classes"
    $coreClasses = Join-Path $projDir "vboot-core\target\classes"

    $needCompile = $Rebuild -or (-not (Test-Path $webClasses)) -or (-not (Test-Path $appClasses)) -or (-not (Test-Path $coreClasses))
    if ($needCompile) {
        if (-not $MavenCmd -or -not (Test-Path $MavenCmd)) { throw "[$Alias] 未检测到 Maven (mvn.cmd)，请安装 Maven 或在 IDEA 中先编译项目" }
        Write-Host "[$Alias] 编译项目..." -ForegroundColor Cyan
        $oldJavaHome = $env:JAVA_HOME
        $env:JAVA_HOME = $BuildJavaHome
        try {
            & $MavenCmd -f (Join-Path $projDir "pom.xml") -pl vboot-web -am compile -DskipTests -q
            if ($LASTEXITCODE -ne 0) { throw "[$Alias] Maven 编译失败 (exit=$LASTEXITCODE)" }
        } finally {
            $env:JAVA_HOME = $oldJavaHome
        }
    }

    # 检查工作区是否切换，或任意 pom.xml 是否比缓存新
    $needCp = $wsChanged -or $RefreshCp -or $Rebuild -or (-not (Test-Path $pathingJar)) -or (-not (Test-Path $rawCpFile))
    if (-not $needCp) {
        $jarTime = (Get-Item $pathingJar).LastWriteTime
        $pomFiles = @(
            (Join-Path $projDir "pom.xml"),
            (Join-Path $projDir "vboot-core\pom.xml"),
            (Join-Path $projDir "vboot-app\pom.xml"),
            (Join-Path $projDir "vboot-web\pom.xml")
        ) | Where-Object { Test-Path $_ }
        foreach ($pf in $pomFiles) {
            if ((Get-Item $pf).LastWriteTime -gt $jarTime) { $needCp = $true; break }
        }
    }

    if ($needCp) {
        if (-not $MavenCmd -or -not (Test-Path $MavenCmd)) { throw "[$Alias] 未检测到 Maven (mvn.cmd)，无法解析依赖" }
        Write-Host "[$Alias] 生成依赖 classpath 缓存..." -ForegroundColor Cyan
        $oldJavaHome = $env:JAVA_HOME
        $env:JAVA_HOME = $BuildJavaHome
        try {
            & $MavenCmd -f (Join-Path $projDir "pom.xml") -pl vboot-web -am dependency:build-classpath "-Dmdep.outputFile=$rawCpFile" -DincludeScope=runtime -o -q
            if ($LASTEXITCODE -ne 0) {
                # 离线失败时回退联网解析一次
                & $MavenCmd -f (Join-Path $projDir "pom.xml") -pl vboot-web -am dependency:build-classpath "-Dmdep.outputFile=$rawCpFile" -DincludeScope=runtime -q
                if ($LASTEXITCODE -ne 0) { throw "[$Alias] Maven 解析依赖失败" }
            }
        } finally {
            $env:JAVA_HOME = $oldJavaHome
        }

        $entries = New-Object System.Collections.Generic.List[string]
        # 1. 本项目编译目录放最前面
        foreach ($c in @($webClasses, $appClasses, $coreClasses)) {
            if (Test-Path $c) { $entries.Add($c) }
        }
        # 2. 项目内自带的本地 lib jar
        $localJars = Get-ChildItem -Path $projDir -Recurse -Depth 5 -Filter "*.jar" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notlike "*\target\*" }
        foreach ($lj in $localJars) { $entries.Add($lj.FullName) }
        # 3. Maven 本地仓库依赖 (排除 vboot-core/app/web 避免串项目，排除冲突的 SLF4J 实现避免覆盖 Logback)
        $rawList = ((Get-Content $rawCpFile -Raw).Trim()) -split ";"
        foreach ($item in $rawList) {
            if (-not $item) { continue }
            if ($item -match '\\vboot-(core|app|web)[^\\]*\.jar$') { continue }
            if ($item -match '\\(slf4j-simple|slf4j-log4j12|slf4j-jdk14|log4j-slf4j-impl)[^\\]*\.jar$') { continue }
            if (-not $entries.Contains($item)) { $entries.Add($item) }
        }

        Build-PathingJar -JarPath $pathingJar -Entries $entries.ToArray()
        Set-Content -Path $wsStamp -Value $projDir -Encoding UTF8
    }

    return $pathingJar
}

function Start-OneService([string]$Alias) {
    $svc = $Services[$Alias]
    $existing = Get-ServicePid $Alias
    if ($existing) {
        Write-Host "[$Alias] 已在运行 (PID=$($existing.Id), 端口=$($svc.Port))" -ForegroundColor Yellow
        return
    }
    $occupier = Test-PortInUse $svc.Port
    if ($occupier) {
        if ($Force) {
            Write-Host "[$Alias] 端口 $($svc.Port) 被 PID=$occupier 占用，正在结束旧进程并接管启动..." -ForegroundColor Yellow
            try {
                Stop-Process -Id $occupier -Force -ErrorAction Stop
                for ($w = 0; $w -lt 20; $w++) {
                    if (-not (Test-PortInUse $svc.Port)) { break }
                    Start-Sleep -Milliseconds 150
                }
            } catch {
                Write-Host "[$Alias] 无法结束 PID=$occupier (可能需要管理员权限，请先在 IDEA 停止该服务): $_" -ForegroundColor Red
                return
            }
        } else {
            Write-Host "[$Alias] 端口 $($svc.Port) 已被 PID=$occupier 占用，跳过启动 (可加 -Force 强制接管)" -ForegroundColor Red
            return
        }
    }

    $cpJar = Ensure-ClasspathJar $Alias
    $memMax = if ($Xmx) { $Xmx } else { $svc.Xmx }
    $logFile = Join-Path $LogsDir "$Alias.log"
    $errFile = Join-Path $LogsDir "$Alias.err.log"
    $projDir = Join-Path $WorkspaceRoot $svc.Dir

    $jvmArgs = @(
        "-Xms64m",
        "-Xmx$memMax",
        "-Xss256k",
        "-Xminf0.15",
        "-Xmaxf0.45",
        "-Xshareclasses:name=$CacheName,cacheDir=$CacheDir,nonfatal",
        "-Xscmx192m",
        "-Xjit:codetotal=65536",
        "-XX:+IdleTuningGcOnIdle",
        "-XX:+IdleTuningCompactOnIdle",
        "-XX:IdleTuningMinIdleWaitTime=60",
        "-Dfile.encoding=UTF-8",
        "-Dsun.jnu.encoding=UTF-8",
        "-Djava.net.preferIPv4Stack=true",
        "-Djava.io.tmpdir=$TmpDir",
        "-Dmacherll.service=$Alias",
        "-cp", $cpJar,
        $svc.Main,
        "--spring.profiles.active=$Profile",
        "--logging.config=$([System.Uri]$LogbackFile | Select-Object -ExpandProperty AbsoluteUri)",
        "--server.tomcat.max-threads=50",
        "--server.tomcat.min-spare-threads=8"
    )
    $useLazy = $Lazy -and (-not $NoLazy)
    if ($useLazy) {
        $jvmArgs += "--spring.main.lazy-initialization=true"
    }

    if (Test-Path $logFile) { Clear-Content $logFile -ErrorAction SilentlyContinue }
    if (Test-Path $errFile) { Clear-Content $errFile -ErrorAction SilentlyContinue }

    $proc = Start-Process -FilePath $OpenJ9Java `
        -ArgumentList $jvmArgs `
        -WorkingDirectory $projDir `
        -WindowStyle Hidden `
        -RedirectStandardOutput $logFile `
        -RedirectStandardError $errFile `
        -PassThru

    Set-Content -Path (Join-Path $PidsDir "$Alias.pid") -Value $proc.Id -Encoding Ascii
    Write-Host ("[{0}] 已启动 (PID={1}, Port={2}, Xmx={3}, Profile={4}, Lazy={5})" -f $Alias, $proc.Id, $svc.Port, $memMax, $Profile, $useLazy) -ForegroundColor Green
}

function Stop-OneService([string]$Alias) {
    $svc = $Services[$Alias]
    $proc = Get-ServicePid $Alias
    $pidFile = Join-Path $PidsDir "$Alias.pid"
    if (-not $proc) {
        $occupier = Test-PortInUse $svc.Port
        if ($occupier -and $Force) {
            try {
                Stop-Process -Id $occupier -Force -ErrorAction Stop
                Write-Host "[$Alias] 已停止外部进程 (PID=$occupier, 端口=$($svc.Port))" -ForegroundColor Yellow
            } catch {
                Write-Host "[$Alias] 无法停止外部进程 PID=${occupier}: $_" -ForegroundColor Red
            }
        } else {
            Write-Host "[$Alias] 未运行" -ForegroundColor DarkGray
        }
        if (Test-Path $pidFile) { Remove-Item $pidFile -Force -ErrorAction SilentlyContinue }
        return
    }
    try {
        Stop-Process -Id $proc.Id -Force -ErrorAction Stop
        Write-Host "[$Alias] 已停止 (PID=$($proc.Id))" -ForegroundColor Yellow
    } catch {
        Write-Host "[$Alias] 停止失败: $_" -ForegroundColor Red
    } finally {
        if (Test-Path $pidFile) { Remove-Item $pidFile -Force -ErrorAction SilentlyContinue }
    }
}

function Show-Status {
    $rows = @()
    $totalPrivRam = 0.0
    $totalWs = 0.0
    $runningCount = 0

    # 查询各进程精确的物理独占内存 (与任务管理器一致: WorkingSetPrivate)
    $perfMap = @{}
    try {
        Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name like 'java%'" -ErrorAction SilentlyContinue | ForEach-Object {
            $perfMap[[int]$_.IDProcess] = [math]::Round($_.WorkingSetPrivate / 1MB, 1)
        }
    } catch {}

    foreach ($alias in $Services.Keys) {
        $svc = $Services[$alias]
        $proc = Get-ServicePid $alias
        if ($proc) {
            $runningCount++
            $wsMB   = [math]::Round($proc.WorkingSet64 / 1MB, 1)
            $privRamMB = if ($perfMap.ContainsKey($proc.Id)) { $perfMap[$proc.Id] } else { $wsMB }
            $totalPrivRam += $privRamMB
            $totalWs += $wsMB
            $listening = if (Test-PortInUse $svc.Port) { "UP" } else { "STARTING" }
            $rows += [pscustomobject]@{
                Alias     = $alias
                Port      = $svc.Port
                State     = $listening
                PID       = $proc.Id
                "RAM(MB)" = $privRamMB
                "WS(MB)"  = $wsMB
                Desc      = $svc.Desc
            }
        } else {
            $extPid = Test-PortInUse $svc.Port
            $state = if ($extPid) { "EXT($extPid)" } else { "STOPPED" }
            $rows += [pscustomobject]@{
                Alias     = $alias
                Port      = $svc.Port
                State     = $state
                PID       = "-"
                "RAM(MB)" = "-"
                "WS(MB)"  = "-"
                Desc      = $svc.Desc
            }
        }
    }

    $rows | Format-Table -AutoSize
    Write-Host ("OpenJ9 运行中: {0} 个 | 合计独占物理内存(RAM): {1:N1} MB | 合计工作集(WS,含共享缓存): {2:N1} MB" -f $runningCount, $totalPrivRam, $totalWs) -ForegroundColor Cyan
    Write-Host "提示: RAM(MB) 为任务管理器同口径的独占物理内存；共享类缓存(-Xshareclasses)全机只占 1 份，已自动剔除重复计算。" -ForegroundColor DarkGray
}

function Show-Help {
    Write-Host @"
Macherll OpenJ9 低内存联调工具
用法: .\tools\macherll.cmd <命令> [服务名...] [选项]

常用命令:
  start <服务...>    低内存启动服务 (支持分组: api = oms+wms+order+storage+platform+tms)
                     例: .\tools\macherll.cmd start order storage oms
                         .\tools\macherll.cmd start api
  stop <服务...|all> 停止指定服务或全部停止
  restart <服务...>  重启指定服务
  status             查看所有服务运行状态及内存占用
  logs <服务>        查看日志 (加 -Follow 实时追踪, -Tail 100 指定行数)
  cache              查看 OpenJ9 共享类缓存命中率与占用
  cache-clear        清理并重建 OpenJ9 共享类缓存

可选参数 (配合 start / restart):
  -Profile dev       指定 Spring profile (默认 dev)
  -Xmx 384m          临时覆盖最大堆内存
  -NoLazy            关闭懒加载 (如个别服务需要启动即初始化全部 Bean)
  -Rebuild           强制重新 mvn compile 并刷新依赖缓存
  -RefreshCp         仅刷新依赖 classpath 缓存

可用服务别名:
"@
    foreach ($k in $Services.Keys) {
        $s = $Services[$k]
        Write-Host ("  {0,-10} 端口 {1,-5} 默认Xmx={2,-4} ({3})" -f $k, $s.Port, $s.Xmx, $s.Desc)
    }
}

# ================== 主分发 ==================
switch ($Action) {
    "start" {
        if ($Targets.Count -eq 0) { throw "请指定要启动的服务名，例如: start order storage 或 start api" }
        foreach ($a in (Resolve-Targets $Targets)) { Start-OneService $a }
    }
    "stop" {
        if ($Targets.Count -eq 0) { throw "请指定要停止的服务名，或使用: stop all" }
        foreach ($a in (Resolve-Targets $Targets)) { Stop-OneService $a }
    }
    "restart" {
        if ($Targets.Count -eq 0) { throw "请指定要重启的服务名" }
        $list = Resolve-Targets $Targets
        foreach ($a in $list) { Stop-OneService $a }
        Start-Sleep -Milliseconds 500
        foreach ($a in $list) { Start-OneService $a }
    }
    "status" { Show-Status }
    "list"   { Show-Help }
    "logs" {
        if ($Targets.Count -ne 1) { throw "请指定单个服务名，例如: logs order" }
        $a = @(Resolve-Targets $Targets)[0]
        $logFile = Join-Path $LogsDir "$a.log"
        if (-not (Test-Path $logFile)) { Write-Host "暂无日志文件: $logFile"; break }
        if ($Follow) {
            Get-Content -Path $logFile -Tail $Tail -Wait -Encoding UTF8
        } else {
            Get-Content -Path $logFile -Tail $Tail -Encoding UTF8
        }
    }
    "cache" {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            & $OpenJ9Java "-Xshareclasses:name=$CacheName,cacheDir=$CacheDir,printStats" 2>&1 | ForEach-Object { "$_" }
        } finally {
            $ErrorActionPreference = $prev
        }
    }
    "cache-clear" {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            & $OpenJ9Java "-Xshareclasses:name=$CacheName,cacheDir=$CacheDir,destroy" 2>&1 | ForEach-Object { "$_" }
        } finally {
            $ErrorActionPreference = $prev
        }
    }
    default { Show-Help }
}

param([string]$GamePath = "")
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $here 'Install.log'
$expected = '7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4'
$work = $null
$staged = $null
function Say([string]$message) {
    Write-Host $message
    Add-Content -LiteralPath $log -Value $message -Encoding UTF8
}
function Find-Game([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return $null }
    $path = $path.Trim().Trim('"')
    if (Test-Path -LiteralPath $path -PathType Leaf) { $path = Split-Path -Parent $path }
    if (!(Test-Path -LiteralPath $path -PathType Container)) { return $null }
    $path = (Resolve-Path -LiteralPath $path).Path
    $managed = Join-Path $path 'GraveyardKeeper2_Data\Managed'
    if (!(Test-Path -LiteralPath (Join-Path $path 'GraveyardKeeper2.exe') -PathType Leaf)) { return $null }
    if (!(Test-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -PathType Leaf)) { return $null }
    return [PSCustomObject]@{ Root = $path; Managed = $managed }
}
function Find-AncestorGame([string]$path) {
    $directory = Get-Item -LiteralPath $path
    while ($directory) {
        $game = Find-Game $directory.FullName
        if ($game) { return $game }
        $directory = $directory.Parent
    }
    return $null
}
function Assert-PlainPath([string]$path) {
    if (Test-Path -LiteralPath $path) {
        $item = Get-Item -LiteralPath $path -Force
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw ('Odmowa instalacji przez dowiazanie: ' + $path)
        }
    }
}
function Assert-GameClosed {
    if (Get-Process -Name @('GraveyardKeeper2','GalaxyClient') -ErrorAction SilentlyContinue) {
        throw 'Zamknij gre i GOG Galaxy przed instalacja.'
    }
}
function Assert-Compatible([string]$assembly) {
    $hash = (Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash.ToLowerInvariant()
    Say ('SHA256 Assembly-CSharp.dll: ' + $hash)
    if ($hash -ne $expected) { throw 'Niezgodna wersja DLL. Przerwano bez zmiany plikow gry.' }
}
try {
    Set-Content -LiteralPath $log -Value 'GK2 Honey 0.1.1 alpha - instalator lokalny UTF-8' -Encoding UTF8
    Say 'Kompilacja lokalna. Bez pobierania zaleznosci, bez podmiany plikow gry.'
    if (![string]::IsNullOrWhiteSpace($GamePath)) {
        $game = Find-Game $GamePath
        if (!$game) { throw 'Nieprawidlowa sciezka gry.' }
    } else {
        $game = Find-AncestorGame $here
        if (!$game) { $game = Find-Game (Read-Host 'Podaj pelna sciezke do folderu gry') }
    }
    if (!$game) { throw 'Nie znaleziono GraveyardKeeper2.exe i Assembly-CSharp.dll.' }
    Assert-GameClosed
    Say ('Gra: ' + $game.Root)
    $assembly = Join-Path $game.Managed 'Assembly-CSharp.dll'
    Assert-Compatible $assembly
    $bep = Join-Path $game.Root 'BepInEx'
    $core = Join-Path $bep 'core'
    $plugins = Join-Path $bep 'plugins'
    $dest = Join-Path $plugins 'GK2.Honey'
    $destDll = Join-Path $dest 'GK2.Honey.dll'
    foreach ($path in @($bep,$core,$plugins,$dest,$destDll)) { Assert-PlainPath $path }
    if (Test-Path -LiteralPath $destDll) {
        $oldName = [System.Reflection.AssemblyName]::GetAssemblyName($destDll)
        if ($oldName.Name -ne 'GK2.Honey') { throw 'Istniejacy DLL ma inna tozsamosc. Odmowa aktualizacji.' }
        Say 'Wykryto poprzedni DLL GK2 Honey. Aktualizacja po poprawnej kompilacji.'
    }
    if (!(Test-Path -LiteralPath (Join-Path $core 'BepInEx.dll') -PathType Leaf)) { throw 'Brak BepInEx 5. Zainstaluj loader i uruchom gre raz przed instalacja.' }
    $sources = @((Join-Path $here 'src\Honey.cs'), (Join-Path $here 'src\Harvest.cs'), (Join-Path $here 'src\DemandCycle.cs'))
    foreach ($source in $sources) {
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw ('Brak kodu zrodlowego: ' + $source) }
    }
    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('GK2Honey_' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $output = Join-Path $work 'GK2.Honey.dll'
    $refs = New-Object 'System.Collections.Generic.List[string]'
    $required = @('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','LazyBearTechnology.dll','UnityEngine.CoreModule.dll')
    foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll','netstandard.dll','Assembly-CSharp.dll','LazyBearTechnology.dll','UnityEngine.dll','UnityEngine.CoreModule.dll')) {
        $path = Join-Path $game.Managed $name
        if (Test-Path -LiteralPath $path -PathType Leaf) { $refs.Add($path) }
        elseif ($required -contains $name) { throw ('Brak wymaganej biblioteki: ' + $name) }
    }
    if (!(Test-Path -LiteralPath (Join-Path $core '0Harmony.dll') -PathType Leaf)) { throw 'Brak HarmonyX (0Harmony.dll) w BepInEx/core.' }
    $refs.Add((Join-Path $core 'BepInEx.dll'))
    $refs.Add((Join-Path $core '0Harmony.dll'))
    $facades = Join-Path $game.Managed 'Facades'
    if (Test-Path -LiteralPath $facades) {
        foreach ($dll in (Get-ChildItem -LiteralPath $facades -Filter '*.dll' -File)) {
            if (!(Test-Path -LiteralPath (Join-Path $game.Managed $dll.Name))) { $refs.Add($dll.FullName) }
        }
    }
    $csc = @((Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'), (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    $compilerArgs = @('/nologo','/nostdlib+','/target:library','/langversion:5','/optimize+','/codepage:65001',('/out:"'+$output+'"'))
    foreach ($r in $refs) { $compilerArgs += ('/reference:"'+$r+'"') }
    foreach ($source in $sources) { $compilerArgs += ('"'+$source+'"') }
    $rsp = Join-Path $work 'compile.rsp'
    [System.IO.File]::WriteAllLines($rsp,[string[]]$compilerArgs,[System.Text.Encoding]::UTF8)
    $ok = $false
    if ($csc) {
        Say ('Kompilator Windows: '+$csc)
        $compilerLog = & $csc '/noconfig' ("@"+$rsp) 2>&1
        $code = $LASTEXITCODE
        $compilerLog | ForEach-Object { Say ([string]$_) }
        $ok = $code -eq 0 -and (Test-Path -LiteralPath $output -PathType Leaf)
    }
    if (!$ok) {
        if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Force }
        $dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
        if ($dotnet) {
            $sdks = & $dotnet.Source --list-sdks
            $found = @($sdks | ForEach-Object { if ($_ -match '^([^ ]+)\s+\[(.+)\]$') { Join-Path (Join-Path $Matches[2] $Matches[1]) 'Roslyn\bincore\csc.dll' } } | Where-Object { Test-Path -LiteralPath $_ })
            if ($found.Count -gt 0) {
                Say 'Proba kompilacji Roslyn z lokalnego SDK .NET.'
                $compilerLog = & $dotnet.Source $found[-1] '/noconfig' ("@"+$rsp) 2>&1
                $code = $LASTEXITCODE
                $compilerLog | ForEach-Object { Say ([string]$_) }
                $ok = $code -eq 0 -and (Test-Path -LiteralPath $output -PathType Leaf)
            }
        }
    }
    if (!$ok) { throw 'Kompilacja nie powiodla sie. Nie zainstalowano pluginu. Wyslij Install.log.' }
    Assert-GameClosed
    Assert-Compatible $assembly
    foreach ($path in @($bep,$core,$plugins,$dest,$destDll)) { Assert-PlainPath $path }
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    if (Test-Path -LiteralPath $destDll -PathType Leaf) {
        $oldName = [System.Reflection.AssemblyName]::GetAssemblyName($destDll)
        if ($oldName.Name -ne 'GK2.Honey') { throw 'Istniejacy DLL ma inna tozsamosc. Odmowa aktualizacji.' }
        # Archive outside BepInEx so the loader cannot load two copies of the plugin.
        $backupRoot = Join-Path $game.Root 'GK2-Mod-Backups'
        $backupDir = Join-Path $backupRoot 'Honey'
        foreach ($path in @($backupRoot,$backupDir)) { Assert-PlainPath $path }
        New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
        $unique = [Guid]::NewGuid().ToString('N')
        $backup = Join-Path $backupDir (('GK2.Honey-{0}-{1}.dll.bak' -f (Get-Date -Format 'yyyyMMdd-HHmmss'),$unique))
        $staged = Join-Path $dest ('update-'+$unique+'.tmp')
        [System.IO.File]::Copy($output,$staged,$false)
        Assert-GameClosed
        [System.IO.File]::Replace($staged,$destDll,$backup)
        Say ('KOPIA POPRZEDNIEJ WERSJI: ' + $backup)
    } else {
        [System.IO.File]::Copy($output,$destDll,$false)
    }
    Say ('ZAINSTALOWANO: ' + $destDll)
    Say 'Uruchom gre, wczytaj zapis jednoosobowy. Ogrodnik w winnicy sam sprawdzi ule.'
    Say 'Przy problemach wyslij BepInEx\LogOutput.log i Install.log.'
    exit 0
} catch {
    $message = 'BLAD: ' + $_.Exception.Message
    Write-Host $message -ForegroundColor Red
    try { Add-Content -LiteralPath $log -Value $message -Encoding UTF8 } catch {}
    exit 1
} finally {
    if ($staged -and (Test-Path -LiteralPath $staged)) { Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue }
    if ($work -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}

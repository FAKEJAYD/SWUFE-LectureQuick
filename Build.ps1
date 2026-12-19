#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Workspace=$PSScriptRoot,
    [string]$Output,
    [switch]$WindowTests
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if(-not $IsWindows){throw 'Windows x64 is required.'}
$root=(Resolve-Path -LiteralPath $Workspace).Path
if(-not (Test-Path -LiteralPath (Join-Path $root 'App/LectureQuick.csproj'))){throw 'Workspace must point to the source root.'}
$original=Get-Location
function Invoke-LectureDotNet {
    & dotnet @args
    if($LASTEXITCODE -ne 0){throw "dotnet exited with $LASTEXITCODE"}
}
function Invoke-LectureWindowTest([string]$Program,[string]$Arguments,[string]$Proof,[string]$Expected){
    $p=Start-Process -FilePath $Program -WindowStyle Hidden -PassThru -ArgumentList $Arguments
    if(-not $p.WaitForExit(90000) -or $p.ExitCode -ne 0 -or !(Test-Path -LiteralPath $Proof) -or
       !(Select-String -LiteralPath $Proof -SimpleMatch -Quiet -Pattern $Expected)){throw "Check $Proof"}
}
try{
    Set-Location -LiteralPath $root
    $id=([Guid]::NewGuid().ToString('N'))
    $temp=Join-Path $root "artifacts/build-$id"
    if(!$Output){$Output=Join-Path $temp 'dist'}
    $stage=Join-Path $temp 'windows'
    $src=Join-Path $temp 'source'
    New-Item -Type Directory -Force -Path $Output,$stage,$src | Out-Null
    $Output=(Resolve-Path -LiteralPath $Output).Path
    $windowsZip=Join-Path $Output 'LectureQuick-Windows-x64.zip'
    $sourceZip=Join-Path $Output 'LectureQuick-Source.zip'
    $sums=Join-Path $Output 'SHA256SUMS.txt'
    foreach($file in @($windowsZip,$sourceZip,$sums)){if(Test-Path -LiteralPath $file){throw "Existing release preserved. Choose a fresh output folder. $file"}}
    foreach($project in @('Tests/Tests.csproj','Integration/Integration.csproj','Soak/Soak.csproj','App/LectureQuick.csproj')){
        Invoke-LectureDotNet restore $project --locked-mode --configfile NuGet.Config
        if($project -notlike 'App/*'){Invoke-LectureDotNet build $project --no-restore -c Release '-p:UseSharedCompilation=false' -v quiet}
    }
    Invoke-LectureDotNet artifacts/bin/Tests/release/Tests.dll
    Invoke-LectureDotNet publish App/LectureQuick.csproj --no-restore -r win-x64 -c Release --self-contained true '-p:UseSharedCompilation=false' '-p:DebugType=None' -o "$temp/publish"
    Copy-Item -LiteralPath "$root/LICENSE","$temp/publish/LectureQuick.exe","$root/快速上手.txt","$root/Docs/手把手图解.html" -Destination $stage
    Copy-Item -LiteralPath "$root/Notices" -Recurse -Destination $stage
    if($WindowTests){
        New-Item -Type Directory -Path "$temp/ui","$temp/integration" | Out-Null
        Invoke-LectureWindowTest "$root/artifacts/bin/Integration/release_win-x64/Integration.exe" ('"'+$temp+'\integration"') "$temp/integration/result.txt" 'PASS complete'
        Invoke-LectureWindowTest "$stage/LectureQuick.exe" ('--offline-ui-test "'+$temp+'\ui"') "$temp/ui/ui-pass.txt" 'PASS WebView2'
    }
    $extensions=@('.cs','.csproj','.props','.html','.css','.js','.ico','.txt','.md','.ps1','.json','.Config','.png','.yml','.svg','.woff2')
    foreach($subdir in @('App','Core','Integration','Soak','Tests','Notices','Docs','.github')){
        foreach($f in (Get-ChildItem -LiteralPath "$root/$subdir" -File -Recurse)){
            if($extensions -notcontains $f.Extension -or $f.FullName -match '[\\/](bin|obj|artifacts|\.vs)[\\/]'){continue}
            if($f.Extension -eq '.json' -and $f.Name -ne 'packages.lock.json'){continue}
            $dst=Join-Path $src ([IO.Path]::GetRelativePath($root,$f.FullName))
            New-Item -Type Directory -Force -Path (Split-Path -Parent $dst) | Out-Null
            Copy-Item -LiteralPath $f.FullName -Destination $dst
        }
    }
    foreach($n in @('README.md','Build.ps1','Directory.Build.props','global.json','NuGet.Config','.gitignore','.gitattributes','LICENSE','快速上手.txt')){
        Copy-Item -LiteralPath (Join-Path $root $n) -Destination $src
    }
    [IO.Compression.ZipFile]::CreateFromDirectory($stage,$windowsZip,[IO.Compression.CompressionLevel]::Optimal,$false)
    [IO.Compression.ZipFile]::CreateFromDirectory($src,$sourceZip,[IO.Compression.CompressionLevel]::Optimal,$false)
    @($windowsZip,$sourceZip) | ForEach-Object {
        (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($_)
    } | Set-Content -LiteralPath $sums -Encoding ascii
    Write-Output "Build $temp"
    Get-Content -LiteralPath $sums
}finally{Set-Location -LiteralPath $original}

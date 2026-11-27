param([string]$Source = 'E:\编程\Ai\软件开发大师')
$ErrorActionPreference='Stop'
$javaRoot=Join-Path $Source 'app/src/main/java'
$android=(Get-ChildItem (Join-Path $env:ANDROID_HOME 'platforms/*/android.jar') | Sort-Object FullName -Descending | Select-Object -First 1).FullName
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('exchange-java-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$classes='PartialFillRegression','DepthRegression','IndustryNewsRegression','MarginRegression','ShortSellingRegression','AcquisitionRegression'
$files=foreach ($c in $classes) { $suite=if ($c -eq 'ShortSellingRegression') {'short'} else {'stock'}; Join-Path $Source "tests/$suite/$c.java" }
Push-Location $scratch
try {
    & (Join-Path $env:JAVA_HOME 'bin/javac') --release 8 -encoding UTF-8 -classpath $android -sourcepath $javaRoot -d $scratch @files
    if ($LASTEXITCODE) { throw 'Reference compilation failed' }
    $cp=($scratch,(Join-Path $Source 'tests/.libs/json-20231013.jar'),$android) -join [IO.Path]::PathSeparator
    foreach ($c in $classes) {
        & (Join-Path $env:JAVA_HOME 'bin/java') '-Dfile.encoding=UTF-8' -cp $cp "com.studiomaster.xiaojian.$c"
        if ($LASTEXITCODE) { throw "Reference failed: $c" }
    }
} finally { Pop-Location }

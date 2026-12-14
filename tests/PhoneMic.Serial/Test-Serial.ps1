$ErrorActionPreference = "Stop"
$classes = Join-Path $PSScriptRoot "obj/java"
New-Item -Path $classes -ItemType Directory -Force | Out-Null
& "$env:JAVA_HOME/bin/javac" -encoding UTF-8 -d $classes "$PSScriptRoot/SerialProbe.java" "$PSScriptRoot/../../platforms/android-phone-mic/app/src/main/java/com/xiaoshuang/phonemic/SerialCodec.java"
if ($LASTEXITCODE) { throw "javac failed" }
dotnet run --project $PSScriptRoot -- $classes
if ($LASTEXITCODE) { throw "Serial test failed" }

param(
    [string] $App = (Join-Path $PSScriptRoot '../../安卓'),
    [string] $Cache = (Join-Path ([IO.Path]::GetTempPath()) ('DeskCardRobo-' + [Guid]::NewGuid().ToString('N'))),
    [string] $JavaHome = 'C:/Program Files (x86)/Android/openjdk/jdk-17.0.14',
    [string] $Sdk = '33,35'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$testSource = $PSScriptRoot
$app = (Resolve-Path -LiteralPath $app).Path
$temp = [IO.Path]::GetFullPath($Cache)
Write-Host "Test cache: $temp"
New-Item -ItemType Directory -Path $temp -Force | Out-Null
$oldJava = $env:JAVA_HOME
$oldOpts = $env:MAVEN_OPTS
Push-Location $temp
try {
    $env:JAVA_HOME = $JavaHome
    $env:MAVEN_OPTS = "-Dmaven.repo.local=$temp/m2 -Duser.home=$temp/home -Djava.io.tmpdir=$temp/tmp"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    New-Item -ItemType Directory -Path 'home','tmp','sdk','aars' -Force | Out-Null
    function Get-TestDependency([string]$Url, [string]$Destination, [string]$Digest) {
        if (-not (Test-Path -LiteralPath $Destination -PathType Leaf)) {
            Invoke-WebRequest -Uri $Url -UseBasicParsing -OutFile $Destination -TimeoutSec 360
        }
        if ((Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash -ne $Digest) {
            throw "Unexpected digest for $Destination"
        }
    }
    $central = 'https://repo.maven.apache.org/maven2'
    Get-TestDependency "$central/org/apache/maven/apache-maven/3.9.9/apache-maven-3.9.9-bin.zip" 'maven.zip' '4EC3F26FB1A692473AEA0235C300BD20F0F9FE741947C82C1234CEFD76AC3A3C'
    if (-not (Test-Path -LiteralPath 'apache-maven-3.9.9/bin/mvn.cmd')) {
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $temp 'maven.zip'), $temp)
    }
    $android = "$central/org/robolectric/android-all"
    Get-TestDependency "$android/13-robolectric-9030017/android-all-13-robolectric-9030017.jar" 'sdk/android-all-13-robolectric-9030017.jar' '6E67DCA81D30295E31EE6A28CFB601B6B66AAEAEE51A92386ED099A64CEA5996'
    Get-TestDependency "$android/15-robolectric-12650502/android-all-15-robolectric-12650502.jar" 'sdk/android-all-15-robolectric-12650502.jar' '6C0670454F6FCEE9F1B17AA393E81D71BF26E7E6AE7C5777ED3924B062191D5B'
    $google = 'https://dl.google.com/dl/android/maven2/androidx/test'
    Get-TestDependency "$google/monitor/1.7.2/monitor-1.7.2.aar" 'monitor-1.7.2.aar' '868CC120D10D024B886FA157E1E1EAEE0E6A8E5D55E7F765EF41D8FC0FEA775B'
    Get-TestDependency "$google/espresso/espresso-idling-resource/3.6.1/espresso-idling-resource-3.6.1.aar" 'espresso-idling-resource-3.6.1.aar' 'BC63A8780F1C707724E389F530CB2E1A6847DA97F6A8114604C002ABA2FD86CA'
    foreach ($file in 'monitor-1.7.2','espresso-idling-resource-3.6.1') {
        $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $temp "$file.aar"))
        try {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('classes.jar'), (Join-Path $temp "aars/$file.jar"), $true)
        } finally { $archive.Dispose() }
    }
    Copy-Item -LiteralPath "$PSScriptRoot/pom.xml" -Destination 'pom.xml' -Force
    & './apache-maven-3.9.9/bin/mvn.cmd' --batch-mode -ntp -q org.apache.maven.plugins:maven-dependency-plugin:3.7.1:copy-dependencies "-DoutputDirectory=$temp/deps"
    if ($LASTEXITCODE -ne 0) { throw 'Dependency resolution failed' }

    $cp = "deps/*;aars/*;sdk/android-all-13-robolectric-9030017.jar"
    $dest = Join-Path $temp ('classes-'+[guid]::NewGuid().ToString('N'))
    New-Item -Path $dest -ItemType Directory | Out-Null
    $src = @(Get-ChildItem -LiteralPath "$app/src" -File -Filter *.java -Recurse | Select-Object -ExpandProperty FullName)
    $tests = @(Get-ChildItem -LiteralPath $testSource -File -Filter '*Test.java')
    $files = @($tests | ForEach-Object { $_.FullName })
    $names = @($tests | ForEach-Object { 'com.deskcard.mobile.' + $_.BaseName })
    & "$env:JAVA_HOME/bin/javac.exe" -encoding UTF-8 -cp $cp -d $dest @src @files
    if ($LASTEXITCODE -ne 0) { throw 'Compile failed' }
    if (Test-Path -LiteralPath "$app/src/com/deskcard/mobile/TaskApplication.java") {
        Set-Content -Path "$dest/robolectric.properties" -Encoding ascii -Value 'application=com.deskcard.mobile.TaskApplication'
    }
    & "$env:JAVA_HOME/bin/java.exe" '-Dfile.encoding=UTF-8' "-Duser.home=$temp/home" "-Djava.io.tmpdir=$temp/tmp" '-Drobolectric.offline=true' "-Drobolectric.dependency.dir=$temp/sdk" '-Drobolectric.usePreinstrumentedJars=false' "-Drobolectric.enabledSdks=$sdk" -cp "$dest;$cp" org.junit.runner.JUnitCore @names
    if ($LASTEXITCODE -ne 0) { throw 'Test failed' }
} finally {
    $env:JAVA_HOME = $oldJava
    $env:MAVEN_OPTS = $oldOpts
    Pop-Location
}

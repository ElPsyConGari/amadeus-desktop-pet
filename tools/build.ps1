[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EngineRoot,
    [string]$ArtworkDirectory,
    [string]$CecilPath
)

$ErrorActionPreference = 'Stop'
if ([bool]$ArtworkDirectory -ne [bool]$CecilPath) {
    throw 'For the integration build, supply both -ArtworkDirectory and -CecilPath.'
}

$root = Split-Path -Parent $PSScriptRoot
$managed = Join-Path (Resolve-Path -LiteralPath $EngineRoot).Path 'MateEngineX_Data/Managed'
$engine = Join-Path $managed 'Assembly-CSharp.dll'
$chat = Join-Path $managed 'undream.llmunity.Runtime.dll'

function Assert-OriginalAssembly($file, $expected) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Assembly not found: $file. Use the directory containing MateEngineX.exe."
    }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected) {
        throw "Unexpected binary: $file. Use a clean copy of Public.Release.X3.3.0-HOTFIX-1.zip."
    }
}

Assert-OriginalAssembly $engine 'C29522F2F86ECCC709CE71C18D07CD40AD35BC3DD5501F11FA2D789A39B83148'
Assert-OriginalAssembly $chat '4D8687B085A34F8E77DB40EEAF3F9F784B5CF6F2E0FB6EE692002DFD740CEBCE'

$version = (& dotnet --version | Select-Object -Last 1)
if ($LASTEXITCODE -ne 0 -or !$version) { throw 'Install the .NET SDK, then restart PowerShell.' }
$version = $version.Trim()
$entry = & dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -Last 1
if (!$entry -or $entry -notmatch '\[(.+)\]$') { throw "Cannot locate the .NET SDK $version." }
$compiler = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"

$deps = @(
    'mscorlib','System','System.Core','Newtonsoft.Json','UnityEngine.CoreModule','UnityEngine.AnimationModule',
    'UnityEngine.InputLegacyModule','UnityEngine.AudioModule','UnityEngine.UI','UnityEngine.UIModule',
    'Unity.TextMeshPro','UnityEngine.TextRenderingModule','UnityEngine.ImageConversionModule','UnityEngine.IMGUIModule',
    'Kirurobo.UniWindowController','VRM10','UniGLTF','UniHumanoid','VrmLib','SpringBoneJobs',
    'undream.llmunity.Runtime','Assembly-CSharp'
)
$references = foreach ($name in $deps) {
    '/reference:' + (Get-Item -LiteralPath (Join-Path $managed "$name.dll")).FullName
}
$sources = @(
    Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' |
        Where-Object { $_.Name -notin 'WireAmadeus.cs','ChatWire.cs' }
    Get-ChildItem -LiteralPath (Join-Path $root 'probes') -File -Filter '*.cs'
) | Sort-Object FullName | Select-Object -ExpandProperty FullName

$resources = @()
if ($ArtworkDirectory) {
    $cecil = (Get-Item -LiteralPath $CecilPath).FullName
    if ([Reflection.AssemblyName]::GetAssemblyName($cecil).Version.ToString() -ne '0.11.6.0') {
        throw 'Use Mono.Cecil 0.11.6 from lib/net40.'
    }
    $images = [ordered]@{
        'kurisu-complexion.png' = 'Complexion'
        'wardrobe-icons.png' = 'Wardrobe'
        'desk-props.png' = 'DeskProps'
        'expression-icons.png' = 'Expressions'
        'action-icons.png' = 'Actions'
        'expression-marks.png' = 'ExpressionMarks'
    }
    $resources = foreach ($image in $images.GetEnumerator()) {
        $path = (Get-Item -LiteralPath (Join-Path $ArtworkDirectory $image.Key)).FullName
        "/resource:$path,Kurisu.$($image.Value).png"
    }
}

$output = Join-Path $root ('build/' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $output -Force
$extension = Join-Path $output 'AmadeusDesk.dll'
& dotnet $compiler /nologo /noconfig /nostdlib+ /langversion:latest /target:library /optimize+ "/out:$extension" @references @resources @sources
if ($LASTEXITCODE -ne 0) { throw 'Companion compilation failed.' }

if ($ArtworkDirectory) {
    $netfx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $frameworkRefs = foreach ($name in 'mscorlib','System','System.Core') {
        '/reference:' + (Join-Path $netfx "$name.dll")
    }
    $wire = Join-Path $output 'WireAmadeus.exe'
    Copy-Item -LiteralPath $cecil -Destination (Join-Path $output 'Mono.Cecil.dll')
    & dotnet $compiler /nologo /noconfig /nostdlib+ /target:exe "/out:$wire" @frameworkRefs "/reference:$cecil" (Join-Path $root 'src/WireAmadeus.cs') (Join-Path $root 'src/ChatWire.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Integration tool compilation failed.' }
    & $wire $managed $engine $extension (Join-Path $output 'Assembly-CSharp.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Engine integration failed.' }
    & $wire $chat (Join-Path $output 'undream.llmunity.Runtime.dll') $extension
    if ($LASTEXITCODE -ne 0) { throw 'Chat integration failed.' }
}
Write-Output "Build succeeded: $output"

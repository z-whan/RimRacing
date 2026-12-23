param(
    [string]$GamePath = (Join-Path $PSScriptRoot '../..'),
    [string]$HarmonyPath = (Join-Path $GamePath '../../workshop/content/294100/2009463077/1.7/Assemblies/0Harmony.dll')
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion -lt [version]'7.6') { throw 'Use PowerShell 7.6 or later.' }
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$references = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
$paths = @(Get-ChildItem "$PSHOME/ref/*.dll" | ForEach-Object { Join-Path $GamePath $_.Name } | Where-Object { Test-Path $_ })
$paths += @(Get-ChildItem "$GamePath/System.Private.*.dll" | ForEach-Object FullName)
foreach ($name in 'Assembly-CSharp','UnityStubs','Waylith','Waylith.UnityCompat') {
    $paths += Join-Path $GamePath "$name.dll"
}
$paths += (Resolve-Path -LiteralPath $HarmonyPath).Path
foreach ($path in $paths) {
    $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path))
}
$files = @(Get-ChildItem "$PSScriptRoot/Source" -Filter *.cs -Recurse)
$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($file in $files) {
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName).ReplaceLineEndings("`r`n"), $null, $file.Name))
}
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$assemblyName = 'RimRacing'
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($assemblyName, $trees, $references, $options)
$output = Join-Path $PSScriptRoot 'Assemblies/RimRacing.dll'
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)) | Out-Null
$stream = [IO.MemoryStream]::new()
try {
    $result = $compilation.Emit($stream)
    $result.Diagnostics | Where-Object Severity -in 'Error','Warning' | ForEach-Object { Write-Host $_ }
    if (!$result.Success) { throw 'Compilation failed.' }
    $temp = "$output.$([guid]::NewGuid()).tmp"
    [IO.File]::WriteAllBytes($temp, $stream.ToArray())
    if ([IO.File]::Exists($output)) { [IO.File]::Replace($temp, $output, [NullString]::Value) }
    else { [IO.File]::Move($temp, $output) }
} finally { $stream.Dispose() }
Write-Host "Built $output"

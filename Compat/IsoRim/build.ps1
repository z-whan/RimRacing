# Builds Compat/IsoRim/Assemblies/RimRacing.IsoRim.dll against the shipping RimRacing.dll. Never touches that DLL.
param([Parameter(Mandatory)][string]$GamePath,[Parameter(Mandatory)][string]$IsoRimPath,[Parameter(Mandatory)][string]$HarmonyPath)
$ErrorActionPreference='Stop'
if([Environment]::Version.Major -ne 10){throw 'Use PowerShell 7.6 on .NET 10.'}
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$own="$PSScriptRoot/Assemblies/RimRacing.IsoRim.dll"
$paths=@(Get-ChildItem "$PSHOME/ref/*.dll" | ForEach-Object { Join-Path $GamePath $_.Name } | Where-Object { Test-Path $_ })
$paths += @(Get-ChildItem "$GamePath/System.Private.*.dll" | ForEach-Object FullName)
foreach($name in 'Assembly-CSharp','UnityStubs','Waylith','Waylith.UnityCompat'){$paths+=Join-Path $GamePath "$name.dll"}
$paths+=Join-Path $HarmonyPath '1.7/Assemblies/0Harmony.dll'
$paths+=Join-Path $IsoRimPath '1.7/Assemblies/IsoRim.dll'
$paths+=Join-Path $root 'Assemblies/RimRacing.dll'

$references=[Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach($path in $paths){$references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path))}
$folder='Source'
$trees=[Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
$files=@(Get-ChildItem "$PSScriptRoot/$folder" -Filter *.cs | Sort-Object Name)
foreach($file in $files){
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName),$null,$file.Name))
}
$options=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$name='RimRacing.IsoRim'
$output=$own
$result=$null
$stream=[IO.MemoryStream]::new()
$result=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($name,$trees,$references,$options).Emit($stream)
$result.Diagnostics | Where-Object {$_.Severity -in 'Error','Warning' -and $_.Id -notin 'CS1701','CS1702'} | ForEach-Object {Write-Host $_.ToString()}
if(!$result.Success){throw 'Compilation failed.'}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)) | Out-Null
[IO.File]::WriteAllBytes($output,$stream.ToArray())
Write-Host "Built $output"

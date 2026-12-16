# Runs the mod's systems and the game's real VehicleUtils.ReverseTrain in plain .NET, on copies of the game's DLLs.
# Never writes to the installed game and never installs the mod.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Split-Path -Parent (Split-Path -Parent $root)
$managed = [Environment]::GetEnvironmentVariable('CSII_MANAGEDPATH', 'User')
if (-not $managed) { throw 'CSII_MANAGEDPATH is not set: install the modding toolchain in the game first' }
$utf8 = New-Object Text.UTF8Encoding($false)

[IO.File]::WriteAllText("$root\stubs\EngineStubs.csproj", '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.1</TargetFramework><AllowUnsafeBlocks>true</AllowUnsafeBlocks><AssemblyName>EngineStubs</AssemblyName></PropertyGroup></Project>', $utf8)
[IO.File]::WriteAllText("$root\patcher\Patcher.csproj", "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><Reference Include=`"Colossal.Mono.Cecil`"><HintPath>$managed\Colossal.Mono.Cecil.dll</HintPath></Reference></ItemGroup></Project>", $utf8)
[IO.File]::WriteAllText("$root\runner\Runner.csproj", '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>', $utf8)

New-Item -ItemType Directory -Force "$root\testdll" | Out-Null
$csproj = [IO.File]::ReadAllText("$project\CS2LocomotiveAlwaysLeads.csproj")
$csproj = $csproj.Replace('<AssemblyName>CS2LocomotiveAlwaysLeads<', '<AssemblyName>CS2LocomotiveOfflineTest<')
$csproj = $csproj.Replace('<Compile Include="src\*.cs" />', "<Compile Include=`"$project\src\*.cs;$project\tests\*.cs`" />")
$csproj = $csproj.Replace('<None Include="cs2-train-type-exceptions.json"', "<None Include=`"$project\cs2-train-type-exceptions.json`"")
$csproj = $csproj.Replace('<EmbeddedResource Include="src\', "<EmbeddedResource Include=`"$project\src\")
# Only the test drives the game's train jobs, so only the test needs these.
$csproj = $csproj.Replace('<Reference Include="Game">', '<Reference Include="Colossal.Collections"><Private>false</Private></Reference><Reference Include="Game">')
[IO.File]::WriteAllText("$root\testdll\CS2LocomotiveOfflineTest.csproj", $csproj, $utf8)

$dir = "$root\run"
if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
New-Item -ItemType Directory $dir | Out-Null
foreach ($p in "$root\stubs\EngineStubs.csproj", "$root\patcher\Patcher.csproj", "$root\runner\Runner.csproj", "$root\testdll\CS2LocomotiveOfflineTest.csproj") {
  $out = dotnet build $p -c Release -v minimal
  if ($LASTEXITCODE -ne 0) { $out | Where-Object { $_ -match 'error' } | Select-Object -First 12; throw "build failed: $p" }
}
Get-ChildItem $managed -Filter *.dll | Where-Object { $_.Name -notmatch '^(System|mscorlib|netstandard|Microsoft|Mono)' } | Copy-Item -Destination $dir
Copy-Item "$root\stubs\bin\Release\netstandard2.1\EngineStubs.dll" $dir
Copy-Item "$root\testdll\bin\Release\net48\CS2LocomotiveOfflineTest.dll" $dir
Copy-Item "$project\cs2-train-type-exceptions.json" $dir
dotnet "$root\patcher\bin\Release\net10.0\Patcher.dll" $dir UnityEngine.CoreModule.dll 'Game.dll!Game.Simulation.TransportTrainAISystem,Game.Simulation.SimulationSystem'
dotnet "$root\runner\bin\Release\net10.0\Runner.dll" $dir
exit $LASTEXITCODE

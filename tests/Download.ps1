# Builds the copy people download (one .exe, .NET included), starts it once like a new user would, and zips it.
# Only for the build server: it opens the app on the data of whoever runs it.
param([string]$Tag = "")
$ErrorActionPreference = "Stop"
if ($env:GITHUB_ACTIONS -ne "true") { throw "This runs only on the build server." }

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
if ($Tag -and $Tag -ne "v$version") { throw "The release is called $Tag, but the code it points to is version $version. Delete the release and its tag, then publish again from main." }

dotnet publish src/App/App.csproj -p:PublishProfile=Download -o download
if ($LASTEXITCODE -ne 0) { throw "The build failed." }

# Alone in a folder, as it is after unzipping.
$folder = New-Item -ItemType Directory -Force "$env:RUNNER_TEMP/unzipped"
Copy-Item download/ProjectFileTracker.exe $folder

# Windows takes the icon from the program file. Its own plain icon has no orange in it.
Add-Type -AssemblyName System.Drawing
$icon = [Drawing.Icon]::ExtractAssociatedIcon("$folder/ProjectFileTracker.exe").ToBitmap()
$front = $icon.GetPixel([int]($icon.Width * 0.5), [int]($icon.Height * 0.7))
Write-Output "DOWNLOAD icon $($icon.Width) x $($icon.Height), folder colour $($front.R) $($front.G) $($front.B)"
if ($front.R -lt 200 -or $front.G -gt 190 -or $front.B -gt 110) { throw "The app's icon is missing from the program file." }

foreach ($start in "first", "second") {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  $app = Start-Process "$folder/ProjectFileTracker.exe" -ArgumentList "--no-setup" -PassThru
  while ($app.MainWindowHandle -eq 0 -and -not $app.HasExited -and $clock.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 100; $app.Refresh() }
  Write-Output "DOWNLOAD $start start: window '$($app.MainWindowTitle)' after $($clock.ElapsedMilliseconds) ms"
  if ($app.MainWindowTitle -ne "Project File Tracker $version") { throw "The app did not open." }
  Start-Sleep -Seconds 2
  $null = $app.CloseMainWindow()
  if (-not $app.WaitForExit(30000)) { $app.Kill(); throw "The app did not close." }
}

# Not named ProjectFileTracker...: the installer takes every file beside the app that starts with that.
$zip = "Project-File-Tracker-$version-windows-x64.zip"
Compress-Archive -Path download/ProjectFileTracker.exe -DestinationPath $zip
Write-Output "DOWNLOAD $zip $([math]::Round((Get-Item $zip).Length / 1MB)) MB, SHA-256 $((Get-FileHash $zip).Hash)"

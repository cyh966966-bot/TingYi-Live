# Run from a source checkout with the assets folder from the Windows release.
$ErrorActionPreference='Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$source = $PSScriptRoot
$root = if ((Split-Path -Leaf $source) -eq 'source') { Split-Path -Parent $source } else { $source }
$assets = Join-Path $root 'assets'
$runtime = 'sherpa-onnx.dll','sherpa-onnx-c-api.dll','onnxruntime.dll','model.int8.onnx','silero_vad.onnx','tokens.txt'
foreach ($item in $runtime) {
    if (-not (Test-Path -LiteralPath (Join-Path $assets $item) -PathType Leaf)) {
        throw "缺少 assets\$item。请先解压 v1.1.0 便携版并将 assets 文件夹复制到项目根目录。"
    }
}
$flags = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/target:winexe','/main:Hibiki.App')
$flags += "/out:$root\听译.exe","/win32icon:$source\app.ico"
foreach ($view in 'Main.xaml','Settings.xaml') { $flags+="/resource:$source\$view,$view" }
foreach ($ref in 'System.Net.Http.dll','System.Security.dll','System.Web.Extensions.dll','System.Xaml.dll',"$assets\sherpa-onnx.dll") {
    $flags+="/reference:$ref"
}
foreach ($ref in 'PresentationFramework.dll','PresentationCore.dll','WindowsBase.dll') { $flags+="/reference:$framework\WPF\$ref" }
foreach ($unit in 'App.cs','Overlay.cs','Capture.cs','Engine.cs','Translate.cs') { $flags+= Join-Path $source $unit }
& "$framework\csc.exe" $flags
if ($LASTEXITCODE -ne 0){ throw 'Build failed.' }
Write-Host '已生成 听译.exe'


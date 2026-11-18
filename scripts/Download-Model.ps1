$ErrorActionPreference = 'Stop'
$modelDir = Join-Path $PSScriptRoot '..\models'
New-Item -ItemType Directory -Force -Path $modelDir | Out-Null
$target = Join-Path $modelDir 'yolox_tiny.onnx'
$temporary = "$target.download"
Invoke-WebRequest 'https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_tiny.onnx' -OutFile $temporary
if ((Get-Item $temporary).Length -lt 1000000) { throw 'Downloaded model is unexpectedly small.' }
$expected = '427CC366D34E27FF7A03E2899B5E3671425C262EA2291F88BB942BC1CC70B0F7'
if ((Get-FileHash -Algorithm SHA256 $temporary).Hash -ne $expected) { throw 'Model SHA256 mismatch. Do not use this download.' }
Move-Item -LiteralPath $temporary -Destination $target -Force
Invoke-WebRequest 'https://raw.githubusercontent.com/Megvii-BaseDetection/YOLOX/main/LICENSE' -OutFile (Join-Path $modelDir 'YOLOX-LICENSE.txt')
Get-FileHash -Algorithm SHA256 $target

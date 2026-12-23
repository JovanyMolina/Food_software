# Exporta los flyers de flyers.html a PNG (1080 x 1350) en la carpeta png\
# Uso: powershell -ExecutionPolicy Bypass -File exportar-flyers.ps1

$ErrorActionPreference = "Stop"
$carpeta = $PSScriptRoot
$salida  = Join-Path $carpeta "png"
New-Item -ItemType Directory -Force $salida | Out-Null

$navegador = @(
    "C:\Program Files\Google\Chrome\Application\chrome.exe",
    "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $navegador) { throw "No encontré Chrome ni Edge." }

$nombres = @(
    "1-sin-internet",
    "2-multicaja",
    "3-corte-de-caja",
    "4-inventario-recetas",
    "5-seguridad-pin",
    "6-todo-en-uno",
    "7-adios-libreta",
    "8-reportes",
    "9-cocina",
    "10-mesa-llevar-domicilio",
    "11-respaldos",
    "12-ano-nuevo"
)

$perfil = Join-Path $env:TEMP "foodpos-flyers-perfil"
# Chrome escribe avisos en stderr; no son errores
$ErrorActionPreference = "Continue"

$url = "file:///" + ((Join-Path $carpeta "flyers.html") -replace "\\", "/")

for ($i = 0; $i -lt $nombres.Count; $i++) {
    $png = Join-Path $salida ("flyer-" + $nombres[$i] + ".png")
    & $navegador --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 "--user-data-dir=$perfil" `
        --window-size=1080,1350 --virtual-time-budget=2000 `
        "--screenshot=$png" "$url#$($i + 1)" 2>&1 | Out-Null
    Write-Host "Listo: $png"
}

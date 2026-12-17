# FoodPOS - red de esta PC para los celulares y tabletas.
#
#   diagnostico  Solo lee: redes conectadas, Firewall de Windows y zona Wi-Fi (zona con cobertura inalambrica movil).
#   encender     Enciende la zona Wi-Fi de Windows.
#   apagar       Apaga la zona Wi-Fi de Windows.
#   firewall     Agrega la regla "FoodPOS celulares" (puerto TCP, solo equipos de la red local) y quita las reglas
#                que bloquean FoodPOS. FoodPOS lo ejecuta con permiso de administrador (Windows lo pregunta).
#
# Responde siempre una sola linea JSON.
param(
    [ValidateSet('diagnostico', 'encender', 'apagar', 'firewall')] [string] $Accion = 'diagnostico',
    [string] $Programa = '',
    [int] $Puerto = 0
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$NombreRegla = 'FoodPOS celulares'
$Entrada = 1     # NET_FW_RULE_DIR_IN
$Permitir = 1    # NET_FW_ACTION_ALLOW
$Bloquear = 0    # NET_FW_ACTION_BLOCK

function Responder($Datos) {
    $Datos | ConvertTo-Json -Depth 5 -Compress
}

# ----- Zona Wi-Fi (API de Windows 10/11) -----

function Cargar-Zona {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $null = [Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType = WindowsRuntime]
    $null = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager, Windows.Networking.NetworkOperators, ContentType = WindowsRuntime]
}

# Windows comparte una conexion: la de internet o, si no hay, cualquier red conectada (cable al modem, otro Wi-Fi).
function Perfil-Para-Compartir {
    $perfil = [Windows.Networking.Connectivity.NetworkInformation]::GetInternetConnectionProfile()
    if ($null -eq $perfil) {
        $perfil = [Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles() |
            Where-Object { "$($_.GetNetworkConnectivityLevel())" -ne 'None' } | Select-Object -First 1
    }
    $perfil
}

function Esperar($Operacion, [Type] $Tipo) {
    $metodo = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    } | Select-Object -First 1
    $tarea = $metodo.MakeGenericMethod($Tipo).Invoke($null, @($Operacion))
    if (-not $tarea.Wait(30000)) { throw 'Windows tardo demasiado en responder.' }
    $tarea.Result
}

function Estado-Zona {
    try {
        Cargar-Zona
        $perfil = Perfil-Para-Compartir
        if ($null -eq $perfil) { return @{ capacidad = 'SinConexion' } }
        $tipo = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager]
        $capacidad = "$($tipo::GetTetheringCapabilityFromConnectionProfile($perfil))"
        if ($capacidad -ne 'Enabled') { return @{ capacidad = $capacidad } }
        $zona = $tipo::CreateFromConnectionProfile($perfil)
        $ajustes = $zona.GetCurrentAccessPointConfiguration()
        @{
            capacidad = $capacidad
            encendida = ("$($zona.TetheringOperationalState)" -eq 'On')
            nombre    = $ajustes.Ssid
            clave     = $ajustes.Passphrase
            clientes  = [int]$zona.ClientCount
            maximo    = [int]$zona.MaxClientCount
        }
    }
    catch {
        @{ capacidad = 'Error'; error = $_.Exception.Message }
    }
}

function Cambiar-Zona([bool] $Encender) {
    try {
        Cargar-Zona
        $perfil = Perfil-Para-Compartir
        if ($null -eq $perfil) { return @{ ok = $false; estado = 'SinConexion' } }
        $tipo = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager]
        $capacidad = "$($tipo::GetTetheringCapabilityFromConnectionProfile($perfil))"
        if ($capacidad -ne 'Enabled') { return @{ ok = $false; estado = $capacidad } }
        $zona = $tipo::CreateFromConnectionProfile($perfil)
        $encendida = "$($zona.TetheringOperationalState)" -eq 'On'
        if ($encendida -eq $Encender) { return @{ ok = $true; estado = 'Success' } }
        $operacion = if ($Encender) { $zona.StartTetheringAsync() } else { $zona.StopTetheringAsync() }
        $resultado = Esperar $operacion ([Windows.Networking.NetworkOperators.NetworkOperatorTetheringOperationResult])
        @{ ok = ("$($resultado.Status)" -eq 'Success'); estado = "$($resultado.Status)"; detalle = $resultado.AdditionalErrorMessage }
    }
    catch {
        @{ ok = $false; estado = 'Error'; detalle = $_.Exception.Message }
    }
}

# ----- Firewall de Windows -----

function Es-Bloqueo-Del-Programa($Regla) {
    $Programa -and $Regla.ApplicationName -and ($Regla.ApplicationName -ieq $Programa) -and
        $Regla.Enabled -and $Regla.Direction -eq $Entrada -and $Regla.Action -eq $Bloquear
}

function Estado-Firewall {
    try {
        $politica = New-Object -ComObject HNetCfg.FwPolicy2
        $activos = $politica.CurrentProfileTypes
        $encendido = $false
        foreach ($tipo in 1, 2, 4) {
            if (($activos -band $tipo) -and $politica.FirewallEnabled($tipo)) { $encendido = $true }
        }
        $puertos = @()
        $bloqueos = 0
        foreach ($regla in $politica.Rules) {
            if ($regla.Name -eq $NombreRegla -and $regla.Enabled -and $regla.Direction -eq $Entrada -and $regla.Action -eq $Permitir) {
                $puertos += "$($regla.LocalPorts)"
            }
            elseif (Es-Bloqueo-Del-Programa $regla) { $bloqueos++ }
        }
        @{ activo = $encendido; puertos = @($puertos); bloqueos = $bloqueos }
    }
    catch {
        @{ activo = $false; puertos = @(); bloqueos = 0; error = $_.Exception.Message }
    }
}

function Redes-Conectadas {
    try {
        @(Get-NetConnectionProfile | ForEach-Object { @{ nombre = "$($_.InterfaceAlias)"; perfil = "$($_.NetworkCategory)" } })
    }
    catch { @() }
}

function Permitir-En-Firewall {
    if ($Puerto -lt 1024 -or $Puerto -gt 65535) { throw 'Puerto no valido.' }
    $politica = New-Object -ComObject HNetCfg.FwPolicy2

    # Reglas viejas de FoodPOS y reglas que bloquean el programa (por ejemplo, si alguien pulso "Cancelar" en el aviso de Windows).
    for ($vuelta = 0; $vuelta -lt 50; $vuelta++) {
        $sobra = $politica.Rules | Where-Object { $_.Name -eq $NombreRegla -or (Es-Bloqueo-Del-Programa $_) } | Select-Object -First 1
        if ($null -eq $sobra) { break }
        $politica.Rules.Remove($sobra.Name)
    }

    $regla = New-Object -ComObject HNetCfg.FWRule
    $regla.Name = $NombreRegla
    $regla.Description = 'Deja que los celulares y tabletas del personal abran FoodPOS. Solo equipos de la red local.'
    $regla.Protocol = 6                 # TCP
    $regla.LocalPorts = "$Puerto"
    $regla.RemoteAddresses = 'LocalSubnet'
    $regla.Direction = $Entrada
    $regla.Action = $Permitir
    $regla.Profiles = 0x7FFFFFFF        # privada, publica y dominio: la red del negocio a veces queda como "publica"
    $regla.Enabled = $true
    $politica.Rules.Add($regla)
}

switch ($Accion) {
    'diagnostico' { Responder @{ redes = @(Redes-Conectadas); firewall = (Estado-Firewall); zona = (Estado-Zona) } }
    'encender' { Responder (Cambiar-Zona $true) }
    'apagar' { Responder (Cambiar-Zona $false) }
    'firewall' {
        try { Permitir-En-Firewall; exit 0 }
        catch { exit 1 }
    }
}

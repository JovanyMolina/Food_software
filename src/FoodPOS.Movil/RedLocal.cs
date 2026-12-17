using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace FoodPOS.Movil;

/// <summary>Dirección de esta PC en la red del negocio.</summary>
/// <param name="EsZonaWifi">true si es la zona Wi-Fi que crea esta misma PC (Windows le da 192.168.137.1).</param>
public record DireccionRed(string Ip, string Conexion, bool EsWifi, bool EsZonaWifi = false);

public static class RedLocal
{
    /// <summary>Direcciones por las que un celular puede llegar a esta PC. La más probable va primero.</summary>
    public static List<DireccionRed> ObtenerDirecciones()
    {
        var lista = new List<(DireccionRed Direccion, bool TieneRouter)>();
        foreach (var red in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (red.OperationalStatus != OperationalStatus.Up || red.NetworkInterfaceType == NetworkInterfaceType.Loopback || EsVirtual(red)) continue;
            var propiedades = red.GetIPProperties();
            var tieneRouter = propiedades.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var ip in propiedades.UnicastAddresses.Select(d => d.Address))
                if (ip.AddressFamily == AddressFamily.InterNetwork && EsLocal(ip) && !ip.ToString().StartsWith("169.254."))
                    lista.Add((new DireccionRed(ip.ToString(), red.Name, red.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                        red.Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) || ip.ToString().StartsWith("192.168.137.")), tieneRouter));
        }
        return lista.OrderByDescending(d => d.TieneRouter).Select(d => d.Direccion).ToList();
    }

    // Redes internas de Docker, WSL y máquinas virtuales: los celulares no llegan por ahí.
    private static bool EsVirtual(NetworkInterface red) =>
        new[] { "Hyper-V", "VirtualBox", "VMware", "WSL", "Docker", "TAP-", "VPN" }
            .Any(v => red.Description.Contains(v, StringComparison.OrdinalIgnoreCase) || red.Name.Contains(v, StringComparison.OrdinalIgnoreCase));

    /// <summary>true si la dirección es de una red privada (nunca de internet).</summary>
    public static bool EsLocal(IPAddress? ip)
    {
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }
}

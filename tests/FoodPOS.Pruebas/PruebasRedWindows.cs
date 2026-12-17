using FoodPOS.Movil;
using Xunit;

namespace FoodPOS.Pruebas;

/// <summary>Avisos de red, Firewall y zona Wi-Fi de la PC que atiende a los celulares.</summary>
public class PruebasRedWindows
{
    private static DiagnosticoRed Diagnostico(bool firewall = true, int[]? puertos = null, int bloqueos = 0, string capacidad = "Enabled", bool encendida = false) =>
        new(new List<RedConectada> { new("Wi-Fi", "Public") }, firewall, (puertos ?? Array.Empty<int>()).ToList(), bloqueos,
            new EstadoZonaWifi(capacidad, encendida, "Cocina", "clave123", 0, 8, null));

    [Fact]
    public void Lee_lo_que_responde_el_script()
    {
        const string json = """
            {"redes":{"nombre":"Wi-Fi","perfil":"Public"},
             "firewall":{"puertos":"8080,9090","bloqueos":2,"activo":true},
             "zona":{"capacidad":"Enabled","encendida":true,"nombre":"Señal café","clave":"abc12345","clientes":3,"maximo":8}}
            """;
        var red = RedWindows.LeerDiagnostico(json);

        Assert.Equal(new RedConectada("Wi-Fi", "Public"), Assert.Single(red.Redes)); // PowerShell manda un objeto si solo hay uno
        Assert.True(red.FirewallActivo);
        Assert.Equal(new[] { 8080, 9090 }, red.PuertosPermitidos);
        Assert.Equal(2, red.ReglasQueBloquean);
        Assert.Equal(new EstadoZonaWifi("Enabled", true, "Señal café", "abc12345", 3, 8, null), red.Zona);
        Assert.True(red.Zona.Disponible);
    }

    [Fact]
    public void Un_diagnostico_incompleto_no_truena()
    {
        var red = RedWindows.LeerDiagnostico("""{"redes":[],"zona":{"capacidad":"SinConexion"}}""");
        Assert.Empty(red.Redes);
        Assert.False(red.FirewallActivo);
        Assert.Empty(red.PuertosPermitidos);
        Assert.False(red.Zona.Disponible);
        Assert.Contains("cable", RedWindows.MensajeZona(red.Zona.Capacidad));
    }

    [Fact]
    public void Sin_regla_del_firewall_pide_permitirla()
    {
        var aviso = Assert.Single(RedWindows.Evaluar(Diagnostico(), 8080, direcciones: 1));
        Assert.True(aviso.EsProblema);
        Assert.Equal(AccionRed.PermitirFirewall, aviso.Accion);
    }

    [Fact]
    public void Con_la_regla_del_puerto_todo_esta_bien()
    {
        var aviso = Assert.Single(RedWindows.Evaluar(Diagnostico(puertos: new[] { 8080 }), 8080, 1));
        Assert.False(aviso.EsProblema);
    }

    [Fact]
    public void Una_regla_para_otro_puerto_no_sirve()
    {
        var aviso = Assert.Single(RedWindows.Evaluar(Diagnostico(puertos: new[] { 9000 }), 8080, 1));
        Assert.Equal(AccionRed.PermitirFirewall, aviso.Accion);
        Assert.Contains("otro puerto", aviso.Texto);
    }

    [Fact]
    public void Una_regla_que_bloquea_FoodPOS_gana_aunque_el_puerto_este_permitido()
    {
        var aviso = Assert.Single(RedWindows.Evaluar(Diagnostico(puertos: new[] { 8080 }, bloqueos: 1), 8080, 1));
        Assert.Equal(AccionRed.PermitirFirewall, aviso.Accion);
        Assert.Contains("bloquea", aviso.Texto);
    }

    [Fact]
    public void Con_el_firewall_apagado_no_hace_falta_regla()
    {
        var aviso = Assert.Single(RedWindows.Evaluar(Diagnostico(firewall: false), 8080, 1));
        Assert.False(aviso.EsProblema);
    }

    [Theory]
    [InlineData("Enabled", AccionRed.EncenderZona)]
    [InlineData("SinConexion", AccionRed.Ninguna)]
    [InlineData("DisabledByHardwareLimitation", AccionRed.Ninguna)]
    public void Sin_red_ofrece_la_zona_wifi_si_se_puede(string capacidad, AccionRed esperada)
    {
        var avisos = RedWindows.Evaluar(Diagnostico(firewall: false, capacidad: capacidad), 8080, direcciones: 0);
        var aviso = Assert.Single(avisos);
        Assert.True(aviso.EsProblema);
        Assert.Equal(esperada, aviso.Accion);
    }

    [Theory]
    [InlineData("WiFiDeviceOff", "apagado")]
    [InlineData("DisabledByGroupPolicy", "política")]
    [InlineData("Error", "no pudo")]
    public void Los_motivos_de_Windows_se_explican_en_palabras_sencillas(string estado, string contiene) =>
        Assert.Contains(contiene, RedWindows.MensajeZona(estado, "detalle"));

    [Fact]
    public void El_QR_del_wifi_escapa_los_caracteres_especiales() =>
        Assert.Equal(@"WIFI:T:WPA;S:Mesa\;1;P:a\:b\\c\,d\""e;;", RedWindows.TextoQrWifi("Mesa;1", @"a:b\c,d""e"));

    /// <summary>Corre el script de verdad, solo en modo lectura: no cambia nada en Windows.</summary>
    [Fact]
    public async Task El_diagnostico_real_de_esta_PC_responde()
    {
        var red = await RedWindows.DiagnosticarAsync(@"C:\NoExiste\FoodPOS.exe");
        Assert.NotEqual("Error", red.Zona.Capacidad);
        Assert.Equal(0, red.ReglasQueBloquean);
    }
}

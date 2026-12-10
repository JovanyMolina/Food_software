namespace FoodPOS.Domain.Entidades;

public class Usuario
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>PIN cifrado con BCrypt. Nunca se guarda el PIN en texto.</summary>
    public string PinCifrado { get; set; } = "";
    public RolUsuario Rol { get; set; }
    public bool Activo { get; set; } = true;
    public DateTime FechaCreacion { get; set; } = DateTime.UtcNow;
}

/// <summary>Cada PC que usa el sistema se registra como una terminal.</summary>
public class Terminal
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
    public DateTime UltimaConexion { get; set; } = DateTime.UtcNow;
}

public class Configuracion
{
    public string Clave { get; set; } = "";
    public string Valor { get; set; } = "";
}

/// <summary>Registro de auditoría: quién hizo qué, cuándo y desde qué PC.</summary>
public class Bitacora
{
    public long Id { get; set; }
    public int? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public int? TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public string Accion { get; set; } = "";
    public string? Detalle { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}

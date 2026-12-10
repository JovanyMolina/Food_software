using FoodPOS.Domain.Entidades;

namespace FoodPOS.App;

/// <summary>Datos de la sesión actual en esta PC.</summary>
public static class Sesion
{
    public static Terminal Terminal { get; set; } = null!;
    public static Usuario? Usuario { get; set; }
}

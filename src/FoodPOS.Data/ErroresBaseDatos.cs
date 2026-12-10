using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodPOS.Data;

/// <summary>Convierte los errores técnicos de PostgreSQL en mensajes que entiende el usuario.</summary>
public static class ErroresBaseDatos
{
    public static string MensajeAmigable(Exception error)
    {
        if (error is InvalidOperationException && error.InnerException is null)
            return error.Message; // Validaciones nuestras: ya vienen en español.

        if (error is DbUpdateConcurrencyException)
            return "Otra PC modificó este registro al mismo tiempo. Vuelve a cargarlo e inténtalo de nuevo.";

        if (error.GetBaseException() is PostgresException errorPostgres)
        {
            return errorPostgres.SqlState switch
            {
                PostgresErrorCodes.UniqueViolation => "Ya existe un registro con ese nombre.",
                PostgresErrorCodes.ForeignKeyViolation => "No se puede: este registro está en uso por otros datos.",
                PostgresErrorCodes.CheckViolation => "Hay un valor no permitido (por ejemplo, un precio negativo).",
                PostgresErrorCodes.StringDataRightTruncation => "Uno de los textos es demasiado largo.",
                _ => "Error de base de datos: " + errorPostgres.MessageText,
            };
        }

        if (error.GetBaseException() is NpgsqlException or TimeoutException)
            return "No hay conexión con el servidor de base de datos. Revisa la red o que el servidor esté encendido.";

        return error.GetBaseException().Message;
    }
}

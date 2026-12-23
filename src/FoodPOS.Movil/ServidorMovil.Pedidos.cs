using System.Text.RegularExpressions;
using FoodPOS.Data;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace FoodPOS.Movil;

/// <summary>Mesas, menú y envío a cocina desde el celular (etapa 2).</summary>
public partial class ServidorMovil
{
    private record RenglonCelular(int ProductoId, decimal Cantidad, List<int>? Extras, string? Notas);
    private record DatosEnvio(string? Clave, List<RenglonCelular>? Renglones);

    private void RegistrarPedidos(IEndpointRouteBuilder web)
    {
        Accion(web, "GET", "/api/mesas", contexto => ConSesionAsync(contexto, async _ =>
        {
            var mesas = await _mesas.ObtenerMesasAsync();
            var abiertos = (await _pedidos.ObtenerPedidosAbiertosAsync()).Where(p => p.MesaId is not null)
                .ToDictionary(p => p.MesaId!.Value);
            return Results.Json(mesas.Select(m =>
            {
                abiertos.TryGetValue(m.Id, out var pedido);
                return new
                {
                    m.Id, m.Nombre, zona = m.Zona ?? "", estado = m.Estado.ToString(),
                    mesero = pedido?.Mesero, total = pedido?.Total,
                    minutos = pedido is null ? (int?)null : (int)(DateTime.UtcNow - pedido.FechaApertura).TotalMinutes,
                };
            }));
        }));

        Accion(web, "GET", "/api/menu", contexto => ConSesionAsync(contexto, async _ =>
        {
            var menu = await _catalogo.ObtenerMenuAsync();
            return Results.Json(menu.GroupBy(p => p.Categoria!.Nombre).Select(g => new
            {
                nombre = g.Key,
                productos = g.Select(p => new
                {
                    p.Id, p.Nombre, p.Precio,
                    agotado = p.ControlarInventario && p.Existencia <= 0,
                    extras = p.Modificadores.Select(m => new { m.Id, m.Nombre, precio = m.PrecioExtra }),
                }),
            }));
        }));

        Accion(web, "GET", "/api/mesas/{id:int}/pedido", contexto => ConSesionAsync(contexto, async _ =>
        {
            var mesaId = int.Parse((string)contexto.Request.RouteValues["id"]!);
            var pedidoId = await _pedidos.ObtenerPedidoAbiertoDeMesaAsync(mesaId);
            var pedido = pedidoId is null ? null : await _pedidos.ObtenerPedidoAsync(pedidoId.Value);
            if (pedido is null) return Results.Json(new { pedido = (object?)null });
            return Results.Json(new
            {
                pedido = new
                {
                    pedido.Folio, mesero = pedido.Mesero?.Nombre, pedido.Total,
                    cuentaPedida = pedido.Mesa?.Estado == EstadoMesa.PorCobrar,
                    renglones = pedido.Detalles.Where(d => d.Estado != EstadoDetalle.Cancelado).Select(d => new
                    {
                        nombre = d.NombreProducto, d.Cantidad, d.Notas, estado = d.Estado.ToString(),
                        extras = d.Modificadores.Select(m => m.Nombre), importe = ServicioPedidos.Importe(d),
                    }),
                },
            });
        }));

        Accion(web, "POST", "/api/mesas/{id:int}/enviar", contexto => ConSesionAsync(contexto, async (usuario, equipo) =>
        {
            var mesaId = int.Parse((string)contexto.Request.RouteValues["id"]!);
            var datos = await LeerAsync<DatosEnvio>(contexto);
            if (datos?.Clave is null || !Regex.IsMatch(datos.Clave, "^[0-9a-f]{16,64}$"))
                throw new InvalidOperationException("Vuelve a cargar la página e inténtalo de nuevo.");
            var renglones = (datos.Renglones ?? new()).Select(r => new RenglonNuevo(r.ProductoId, r.Cantidad, r.Extras, r.Notas)).ToList();

            var resultado = await _envios.EjecutarUnaVezAsync($"{equipo.Id}:{mesaId}:{datos.Clave}",
                () => EnviarACocinaAsync(mesaId, renglones, usuario));
            return Results.Json(resultado);
        }));

        RegistrarCuentaYReimpresion(web);
    }

    private void RegistrarCuentaYReimpresion(IEndpointRouteBuilder web)
    {
        // La mesa queda "por cobrar" (las PCs de caja ven el aviso) y la cuenta sale en la impresora de tickets de esta PC.
        Accion(web, "POST", "/api/mesas/{id:int}/cuenta", contexto => ConSesionAsync(contexto, async usuario =>
        {
            var pedidoId = await PedidoDeLaMesaAsync(contexto);
            await _pedidos.PedirCuentaAsync(pedidoId, usuario.Id, _terminalId);
            string? aviso = null;
            try
            {
                var impresa = _terminalId is int terminal && await _impresion.ImprimirCuentaAsync(pedidoId, terminal);
                if (!impresa) aviso = "La PC servidor no tiene impresora de tickets: la cuenta no se imprimió. En caja ya ven que pidieron la cuenta.";
            }
            catch (Exception error)
            {
                aviso = "La cuenta no se imprimió: " + ErroresBaseDatos.MensajeAmigable(error) + " En caja ya ven que pidieron la cuenta.";
            }
            return Results.Json(new { aviso });
        }));

        // Vuelve a imprimir lo que ya está en cocina, marcado como reimpresión.
        Accion(web, "POST", "/api/mesas/{id:int}/reimprimir", contexto => ConSesionAsync(contexto, async usuario =>
        {
            var pedidoId = await PedidoDeLaMesaAsync(contexto);
            if (_terminalId is not int terminal) return Results.Json(new { aviso = "La PC servidor no tiene impresora de cocina configurada." });
            var impresos = await _impresion.ReimprimirComandaAsync(pedidoId, terminal, usuario.Id);
            return Results.Json(new
            {
                aviso = impresos == 0 ? "La PC servidor no tiene impresora de cocina, o nada de este pedido va a cocina." : null,
            });
        }));
    }

    private async Task<int> PedidoDeLaMesaAsync(HttpContext contexto)
    {
        var mesaId = int.Parse((string)contexto.Request.RouteValues["id"]!);
        return await _pedidos.ObtenerPedidoAbiertoDeMesaAsync(mesaId)
            ?? throw new InvalidOperationException("Esta mesa ya no tiene pedido abierto (quizá ya se cobró).");
    }

    /// <summary>Guarda, manda a cocina e imprime la comanda en la impresora de cocina de esta PC.</summary>
    private async Task<object> EnviarACocinaAsync(int mesaId, List<RenglonNuevo> renglones, Usuario usuario)
    {
        var envio = await _pedidos.TomarPedidoDeMesaAsync(mesaId, renglones, usuario.Id, _terminalId);

        // El pedido ya quedó guardado: si la impresora falla, solo se avisa.
        string? aviso = null;
        try
        {
            var configurada = _terminalId is int terminal && (await _configuracion.ObtenerImpresionAsync(terminal)).Cocina.Configurado;
            if (!configurada)
                aviso = "La PC servidor no tiene impresora de cocina configurada: avisa a cocina en persona.";
            else
                await _impresion.ImprimirComandaAsync(envio.PedidoId, envio.DetallesEnviados, _terminalId!.Value);
        }
        catch (Exception error)
        {
            aviso = "El pedido se guardó, pero la comanda no se imprimió: " + ErroresBaseDatos.MensajeAmigable(error) +
                    " Avisa a cocina en persona.";
        }
        return new { envio.Folio, enviados = envio.DetallesEnviados.Count, aviso };
    }

    /// <summary>Solo deja pasar a un equipo autorizado con una sesión de PIN vigente.</summary>
    private async Task<IResult> ConSesionAsync(HttpContext contexto, Func<Usuario, DispositivoMovil, Task<IResult>> accion)
    {
        var equipo = await BuscarEquipoAsync(contexto);
        var usuario = equipo?.Estado == EstadoDispositivo.Autorizado
            ? await _sesiones.ObtenerUsuarioAsync(contexto.Request.Cookies[CookieSesion], equipo.Id)
            : null;
        if (usuario is null) return Rechazar("Tu sesión terminó. Vuelve a escribir tu PIN.");
        return await accion(usuario, equipo!);
    }

    private Task<IResult> ConSesionAsync(HttpContext contexto, Func<Usuario, Task<IResult>> accion) =>
        ConSesionAsync(contexto, (usuario, _) => accion(usuario));
}

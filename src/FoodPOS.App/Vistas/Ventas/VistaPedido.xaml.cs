using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>Toma de pedido: menú a la izquierda, la cuenta a la derecha.</summary>
public partial class VistaPedido : UserControl
{
    private readonly ServicioPedidos _pedidos = App.Servicios.GetRequiredService<ServicioPedidos>();
    private readonly ServicioCatalogo _catalogo = App.Servicios.GetRequiredService<ServicioCatalogo>();
    private readonly ServicioCaja _caja = App.Servicios.GetRequiredService<ServicioCaja>();
    private readonly ServicioImpresion _impresion = App.Servicios.GetRequiredService<ServicioImpresion>();
    private readonly int _pedidoId;
    private Pedido? _pedido;
    private List<Producto> _menu = new();
    private int? _categoriaElegida;
    private bool _ocupado;

    public VistaPedido(int pedidoId)
    {
        InitializeComponent();
        _pedidoId = pedidoId;
        // El mesero toma pedidos pero no cobra.
        BtnCobrar.Visibility = Sesion.Usuario!.Rol == RolUsuario.Mesero ? Visibility.Collapsed : Visibility.Visible;
        Loaded += async (_, _) =>
        {
            try
            {
                _menu = await _catalogo.ObtenerMenuAsync();
                MostrarCategorias();
                MostrarProductos();
            }
            catch (Exception error)
            {
                Avisos.Error(TxtMensaje, error);
            }
            await CargarPedidoAsync();
        };
    }

    // ===================== Menú =====================

    private void MostrarCategorias()
    {
        PanelCategorias.Children.Clear();
        var categorias = _menu.Select(p => p.Categoria!).DistinctBy(c => c.Id).ToList();
        PanelCategorias.Children.Add(BotonCategoria("Todas", null));
        foreach (var categoria in categorias) PanelCategorias.Children.Add(BotonCategoria(categoria.Nombre, categoria.Id));
    }

    private Button BotonCategoria(string nombre, int? categoriaId)
    {
        var elegida = _categoriaElegida == categoriaId;
        var boton = new Button
        {
            Content = nombre,
            Style = (Style)FindResource(elegida ? "BotonPrimario" : "BotonClaro"),
            Margin = new Thickness(0, 0, 8, 8),
            MinHeight = 38,
        };
        boton.Click += (_, _) =>
        {
            _categoriaElegida = categoriaId;
            MostrarCategorias();
            MostrarProductos();
        };
        return boton;
    }

    private void MostrarProductos()
    {
        PanelProductos.Children.Clear();
        var busqueda = TxtBuscar.Text.Trim();
        var productos = _menu
            .Where(p => _categoriaElegida is null || p.CategoriaId == _categoriaElegida)
            .Where(p => busqueda.Length == 0 || p.Nombre.Contains(busqueda, StringComparison.CurrentCultureIgnoreCase));

        foreach (var producto in productos)
        {
            var contenido = new StackPanel { Width = 128 };
            contenido.Children.Add(new TextBlock { Text = producto.Nombre, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 40 });
            contenido.Children.Add(new TextBlock { Text = Numeros.Dinero(producto.Precio), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
            if (producto.ControlarInventario)
            {
                var agotado = producto.Existencia <= 0;
                contenido.Children.Add(new TextBlock
                {
                    Text = agotado ? "AGOTADO" : $"Quedan {Numeros.Cantidad(producto.Existencia)}",
                    FontSize = 11,
                    Foreground = (Brush)FindResource(agotado || producto.Existencia <= producto.StockMinimo ? "Alerta" : "TextoGris"),
                });
            }
            if (producto.Modificadores.Count > 0)
                contenido.Children.Add(new TextBlock { Text = "+ extras", FontSize = 11, Foreground = (Brush)FindResource("TextoGris") });

            var boton = new Button
            {
                Style = (Style)FindResource("BotonClaro"),
                Content = contenido,
                Width = 150,
                Height = 96,
                Margin = new Thickness(0, 0, 10, 10),
            };
            System.Windows.Automation.AutomationProperties.SetName(boton, "Producto " + producto.Nombre);
            boton.Click += async (_, _) =>
            {
                // Con extras se abre la ventanita; sin extras se agrega 1 directo.
                if (producto.Modificadores.Count > 0) await AgregarConDetalleAsync(producto);
                else await AgregarAsync(producto, 1, null, null);
            };
            boton.MouseRightButtonUp += async (_, _) => await AgregarConDetalleAsync(producto);
            PanelProductos.Children.Add(boton);
        }
    }

    private void Buscar_Cambio(object caja, TextChangedEventArgs evento) => MostrarProductos();

    private async Task AgregarConDetalleAsync(Producto producto)
    {
        var ventana = new VentanaProducto(producto);
        if (ventana.ShowDialog() == true)
            await AgregarAsync(producto, ventana.Cantidad, ventana.ModificadoresElegidos, ventana.Notas);
    }

    private Task AgregarAsync(Producto producto, decimal cantidad, IReadOnlyCollection<int>? modificadores, string? notas) =>
        EjecutarAsync(async () =>
        {
            await _pedidos.AgregarProductoAsync(_pedidoId, producto.Id, cantidad, modificadores, notas);
            await CargarPedidoAsync();
        });

    // ===================== La cuenta =====================

    private async Task CargarPedidoAsync()
    {
        try
        {
            _pedido = await _pedidos.ObtenerPedidoAsync(_pedidoId);
            if (_pedido is null || _pedido.Estado != EstadoPedido.Abierto)
            {
                // Otra PC lo cobró o lo canceló mientras estaba abierto aquí.
                MessageBox.Show("Este pedido ya se cobró o se canceló (quizá desde otra PC).", "Pedido cerrado",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                VolverAlSalon();
                return;
            }
            MostrarPedido(_pedido);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void MostrarPedido(Pedido pedido)
    {
        TxtTituloPedido.Text = pedido.Tipo switch
        {
            TipoPedido.Mesa => $"{pedido.Mesa?.Nombre} · #{pedido.Folio}",
            TipoPedido.Domicilio => $"Domicilio · #{pedido.Folio}",
            _ => $"Para llevar · #{pedido.Folio}",
        };
        var detalle = new List<string> { $"Atiende: {pedido.Mesero?.Nombre}" };
        if (pedido.Mesa?.Estado == EstadoMesa.PorCobrar) detalle.Add("Pidió la cuenta");
        if (pedido.NombreCliente is not null) detalle.Add($"Cliente: {pedido.NombreCliente}");
        if (pedido.Telefono is not null) detalle.Add($"Tel. {pedido.Telefono}");
        if (pedido.Direccion is not null) detalle.Add(pedido.Direccion);
        TxtDetallePedido.Text = string.Join("  ·  ", detalle);

        PanelRenglones.Children.Clear();
        if (pedido.Detalles.Count == 0)
        {
            PanelRenglones.Children.Add(new TextBlock
            {
                Text = "Toca un producto del menú para agregarlo.", Foreground = (Brush)FindResource("TextoGris"),
                FontSize = 14, Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        foreach (var renglon in pedido.Detalles) PanelRenglones.Children.Add(CrearRenglon(renglon));

        TxtImpuestos.Text = Numeros.Dinero(pedido.Impuestos);
        TxtTotal.Text = Numeros.Dinero(pedido.Total);

        var porEnviar = pedido.Detalles.Count(d => d.Estado == EstadoDetalle.Pendiente);
        BtnEnviar.Content = porEnviar == 0 ? "Enviar a cocina" : $"Enviar a cocina ({porEnviar})";
        BtnEnviar.IsEnabled = porEnviar > 0;
        BtnCobrar.IsEnabled = pedido.Detalles.Any(d => d.Estado != EstadoDetalle.Cancelado);
        BtnCambiarMesa.Visibility = pedido.Tipo == TipoPedido.Mesa ? Visibility.Visible : Visibility.Collapsed;
    }

    private UIElement CrearRenglon(PedidoDetalle renglon)
    {
        var cancelado = renglon.Estado == EstadoDetalle.Cancelado;
        var colorTexto = (Brush)FindResource(cancelado ? "TextoGris" : "TextoOscuro");

        var fila = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var cantidad = new TextBlock { Text = Numeros.Cantidad(renglon.Cantidad), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = colorTexto };
        fila.Children.Add(cantidad);

        var descripcion = new StackPanel();
        var nombre = new TextBlock { Text = renglon.NombreProducto, FontSize = 15, Foreground = colorTexto, TextWrapping = TextWrapping.Wrap };
        if (cancelado) nombre.TextDecorations = TextDecorations.Strikethrough;
        descripcion.Children.Add(nombre);
        foreach (var extra in renglon.Modificadores)
            descripcion.Children.Add(Pequeno($"+ {extra.Nombre}" + (extra.Precio > 0 ? $" ({Numeros.Dinero(extra.Precio)})" : "")));
        if (renglon.Notas is not null) descripcion.Children.Add(Pequeno($"Nota: {renglon.Notas}"));
        descripcion.Children.Add(Pequeno(renglon.Estado switch
        {
            EstadoDetalle.Enviado => "✓ En cocina",
            EstadoDetalle.Cancelado => "Cancelado",
            _ => "Sin enviar",
        }, renglon.Estado == EstadoDetalle.Pendiente ? "Acento" : renglon.Estado == EstadoDetalle.Enviado ? "Exito" : "TextoGris"));
        Grid.SetColumn(descripcion, 1);
        fila.Children.Add(descripcion);

        var derecha = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        derecha.Children.Add(new TextBlock
        {
            Text = Numeros.Dinero(ServicioPedidos.Importe(renglon)), FontSize = 15, Foreground = colorTexto,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextDecorations = cancelado ? TextDecorations.Strikethrough : null,
        });
        var acciones = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        if (renglon.Estado == EstadoDetalle.Pendiente)
        {
            acciones.Children.Add(BotonChico("−", $"Menos {renglon.NombreProducto}", () => CambiarCantidadAsync(renglon, renglon.Cantidad - 1)));
            acciones.Children.Add(BotonChico("+", $"Más {renglon.NombreProducto}", () => CambiarCantidadAsync(renglon, renglon.Cantidad + 1)));
            acciones.Children.Add(BotonChico("✕", $"Quitar {renglon.NombreProducto}", () => CambiarCantidadAsync(renglon, 0)));
        }
        else if (renglon.Estado == EstadoDetalle.Enviado)
        {
            acciones.Children.Add(BotonChico("Cancelar", $"Cancelar {renglon.NombreProducto}", () => CancelarRenglonAsync(renglon)));
        }
        derecha.Children.Add(acciones);
        Grid.SetColumn(derecha, 2);
        fila.Children.Add(derecha);

        return new Border
        {
            Child = fila,
            BorderBrush = (Brush)FindResource("Borde"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 4),
        };
    }

    private TextBlock Pequeno(string texto, string color = "TextoGris") =>
        new() { Text = texto, FontSize = 12, Foreground = (Brush)FindResource(color), TextWrapping = TextWrapping.Wrap };

    private Button BotonChico(string texto, string nombreAccesible, Func<Task> accion)
    {
        var boton = new Button
        {
            Content = texto,
            Style = (Style)FindResource("BotonClaro"),
            MinHeight = 30,
            MinWidth = 34,
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(4, 0, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(boton, nombreAccesible);
        boton.Click += async (_, _) => await EjecutarAsync(accion);
        return boton;
    }

    private async Task CambiarCantidadAsync(PedidoDetalle renglon, decimal cantidad)
    {
        await _pedidos.CambiarCantidadAsync(renglon.Id, Math.Max(0, cantidad));
        await CargarPedidoAsync();
    }

    private async Task CancelarRenglonAsync(PedidoDetalle renglon)
    {
        var autorizacion = new VentanaAutorizacion($"Cancelar {Numeros.Cantidad(renglon.Cantidad)} × {renglon.NombreProducto}", "Este producto ya está en cocina.");
        if (autorizacion.ShowDialog() != true) return;
        await _pedidos.CancelarRenglonAsync(renglon.Id, autorizacion.Motivo, Sesion.Usuario!.Id, autorizacion.AutorizoId);
        await CargarPedidoAsync();
        // Se avisa a cocina que ya no lo prepare.
        var problema = await IntentarImprimirAsync(() =>
            _impresion.ImprimirComandaAsync(_pedidoId, new[] { renglon.Id }, Sesion.Terminal.Id, cancelacion: true, motivo: autorizacion.Motivo));
        MostrarResultado($"{renglon.NombreProducto} cancelado.", problema);
    }

    // ===================== Botones de abajo =====================

    private async void Enviar_Click(object boton, RoutedEventArgs evento) => await EjecutarAsync(async () =>
    {
        var enviados = await _pedidos.EnviarACocinaAsync(_pedidoId, Sesion.Usuario!.Id);
        await CargarPedidoAsync();
        var problema = await IntentarImprimirAsync(() =>
            _impresion.ImprimirComandaAsync(_pedidoId, enviados.Select(d => d.Id).ToList(), Sesion.Terminal.Id));
        MostrarResultado(enviados.Count == 1 ? "1 producto enviado a cocina." : $"{enviados.Count} productos enviados a cocina.", problema);
    });

    private async void Cobrar_Click(object boton, RoutedEventArgs evento) => await EjecutarAsync(async () =>
    {
        var caja = await _caja.ObtenerCajaDeTerminalAsync(Sesion.Terminal.Id);
        var turno = caja is null ? null : await _caja.ObtenerSesionAbiertaAsync(caja.Id);
        if (turno is null)
        {
            Avisos.Error(TxtMensaje, caja is null
                ? "Esta PC no tiene caja. Cobra desde la PC de la caja, o el administrador puede asignarle una en Caja."
                : "La caja de esta PC está cerrada. Ábrela en el menú Caja para poder cobrar.");
            return;
        }

        await CargarPedidoAsync();
        if (_pedido is null) return;
        var cobro = new VentanaCobro(_pedido, turno.Id);
        if (cobro.ShowDialog() != true || cobro.Resultado is null)
        {
            await CargarPedidoAsync();
            return;
        }

        var resultado = cobro.Resultado;
        // Comanda de lo que no se había enviado, ticket del cliente y cajón. Si falla, la venta ya quedó guardada.
        var ticketImpreso = false;
        var problema = await IntentarImprimirAsync(async () =>
        {
            await _impresion.ImprimirComandaAsync(_pedidoId, resultado.DetallesEnviados, Sesion.Terminal.Id);
            ticketImpreso = await _impresion.ImprimirTicketCobroAsync(_pedidoId, Sesion.Terminal.Id,
                new DatosCobroTicket(Sesion.Usuario!.Nombre, resultado.Recibido, resultado.Cambio, resultado.EfectivoRecibido));
        });
        MessageBox.Show(
            $"Pedido #{resultado.Folio} cobrado.\n\nTotal: {Numeros.Dinero(resultado.Total)}\nRecibido: {Numeros.Dinero(resultado.Recibido)}" +
            (resultado.EfectivoRecibido > 0 ? $"\n\nCAMBIO: {Numeros.Dinero(resultado.Cambio)}" : "") +
            (ticketImpreso && cobro.PagoConTarjeta ? "\n\nSalieron dos tickets: da el de CLIENTE y engrapa la COPIA DEL NEGOCIO al voucher."
                : ticketImpreso && cobro.PagoConTransferencia ? "\n\nSalieron dos tickets: da el de CLIENTE y guarda la COPIA DEL NEGOCIO." : "") +
            (problema is null ? "" : $"\n\nAviso: la venta quedó guardada, pero no se pudo imprimir.\n{problema}"),
            "Cobrado", MessageBoxButton.OK, problema is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
        VolverAlSalon();
    });

    private async void CambiarMesa_Click(object boton, RoutedEventArgs evento) => await EjecutarAsync(async () =>
    {
        var ventana = new VentanaElegirMesa(_pedido?.MesaId);
        if (ventana.ShowDialog() != true || ventana.MesaElegida is null) return;
        await _pedidos.CambiarMesaAsync(_pedidoId, ventana.MesaElegida.Id);
        await CargarPedidoAsync();
        Avisos.Exito(TxtMensaje, $"El pedido se pasó a {ventana.MesaElegida.Nombre}.");
    });

    private async void CancelarPedido_Click(object boton, RoutedEventArgs evento) => await EjecutarAsync(async () =>
    {
        if (_pedido is null) return;
        var hayEnCocina = _pedido.Detalles.Any(d => d.Estado == EstadoDetalle.Enviado);
        if (hayEnCocina)
        {
            var autorizacion = new VentanaAutorizacion($"Cancelar el pedido #{_pedido.Folio} completo", "Ya hay productos en cocina.");
            if (autorizacion.ShowDialog() != true) return;
            var enCocina = _pedido.Detalles.Where(d => d.Estado == EstadoDetalle.Enviado).Select(d => d.Id).ToList();
            await _pedidos.CancelarPedidoAsync(_pedidoId, autorizacion.Motivo, Sesion.Usuario!.Id, autorizacion.AutorizoId);
            var problema = await IntentarImprimirAsync(() =>
                _impresion.ImprimirComandaAsync(_pedidoId, enCocina, Sesion.Terminal.Id, cancelacion: true, motivo: autorizacion.Motivo));
            if (problema is not null)
                MessageBox.Show($"El pedido se canceló, pero no se pudo avisar a cocina por la impresora:\n{problema}\n\nAvísales en persona.",
                    "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            var respuesta = MessageBox.Show($"¿Cancelar el pedido #{_pedido.Folio}? No se ha enviado nada a cocina.",
                "Cancelar pedido", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (respuesta != MessageBoxResult.Yes) return;
            await _pedidos.CancelarPedidoAsync(_pedidoId, null, Sesion.Usuario!.Id, null);
        }
        VolverAlSalon();
    });

    private async void Cuenta_Click(object boton, RoutedEventArgs evento) => await EjecutarAsync(async () =>
    {
        await _pedidos.PedirCuentaAsync(_pedidoId, Sesion.Usuario!.Id, Sesion.Terminal.Id); // la mesa queda "por cobrar"
        var impresa = false;
        var problema = await IntentarImprimirAsync(async () => impresa = await _impresion.ImprimirCuentaAsync(_pedidoId, Sesion.Terminal.Id));
        if (problema is not null) Avisos.Error(TxtMensaje, problema);
        else if (!impresa) Avisos.Error(TxtMensaje, "Esta PC no tiene impresora de tickets. Configúrala en Administración → Impresoras y ticket.");
        else Avisos.Exito(TxtMensaje, "Cuenta impresa.");
    });

    private async void ReimprimirComanda_Click(object boton, RoutedEventArgs evento) => await EjecutarAsync(async () =>
    {
        var respuesta = MessageBox.Show("Se vuelve a imprimir en cocina todo lo que ya se envió, marcado como REIMPRESIÓN. ¿Continuar?",
            "Reimprimir comanda", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) return;
        var impresos = 0;
        var problema = await IntentarImprimirAsync(async () => impresos = await _impresion.ReimprimirComandaAsync(_pedidoId, Sesion.Terminal.Id, Sesion.Usuario!.Id));
        if (problema is not null) Avisos.Error(TxtMensaje, problema);
        else if (impresos == 0) Avisos.Error(TxtMensaje, "Esta PC no tiene impresora de cocina, o nada de este pedido va a cocina. Revisa Administración → Impresoras y ticket.");
        else Avisos.Exito(TxtMensaje, "Comanda reimpresa.");
    });

    /// <summary>Imprime sin detener la venta: si la impresora falla, devuelve el mensaje en lugar de lanzar el error.</summary>
    private static async Task<string?> IntentarImprimirAsync(Func<Task> imprimir)
    {
        try
        {
            await imprimir();
            return null;
        }
        catch (Exception error)
        {
            return FoodPOS.Data.ErroresBaseDatos.MensajeAmigable(error);
        }
    }

    private void MostrarResultado(string exito, string? problemaImpresion)
    {
        if (problemaImpresion is null) Avisos.Exito(TxtMensaje, exito);
        else Avisos.Error(TxtMensaje, $"{exito} Pero no se pudo imprimir: {problemaImpresion}");
    }

    private void Volver_Click(object boton, RoutedEventArgs evento) => VolverAlSalon();

    private static void VolverAlSalon() => VentanaPrincipal.Actual?.MostrarContenido(new VistaVentas());

    /// <summary>Evita dobles clics mientras se guarda y muestra cualquier error en la cuenta.</summary>
    private async Task EjecutarAsync(Func<Task> accion)
    {
        if (_ocupado) return;
        _ocupado = true;
        try
        {
            Avisos.Limpiar(TxtMensaje);
            await accion();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
            await CargarPedidoAsync();
        }
        finally
        {
            _ocupado = false;
        }
    }
}

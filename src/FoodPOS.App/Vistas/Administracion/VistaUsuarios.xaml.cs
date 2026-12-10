using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public partial class VistaUsuarios : UserControl
{
    private readonly ServicioUsuarios _usuarios = App.Servicios.GetRequiredService<ServicioUsuarios>();
    private Usuario? _usuarioEnEdicion; // null = nuevo

    private static readonly Dictionary<RolUsuario, string> DescripcionRoles = new()
    {
        [RolUsuario.Administrador] = "Todo: catálogo, usuarios, cortes, cancelaciones y reportes.",
        [RolUsuario.Cajero] = "Abre y cierra caja, cobra y toma pedidos.",
        [RolUsuario.Mesero] = "Toma pedidos y los envía a cocina. No cobra.",
    };

    public VistaUsuarios()
    {
        InitializeComponent();
        ListaRoles.ItemsSource = Enum.GetValues<RolUsuario>();
        ListaRoles.SelectionChanged += (_, _) =>
            TxtDescripcionRol.Text = ListaRoles.SelectedItem is RolUsuario rol ? DescripcionRoles[rol] : "";
        ListaRoles.SelectedItem = RolUsuario.Mesero;
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            var usuarios = await _usuarios.ObtenerUsuariosAsync();
            TablaUsuarios.ItemsSource = usuarios;
            if (seleccionarId is not null)
                TablaUsuarios.SelectedItem = usuarios.FirstOrDefault(u => u.Id == seleccionarId);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void Tabla_SeleccionCambio(object tabla, SelectionChangedEventArgs evento)
    {
        if (TablaUsuarios.SelectedItem is not Usuario usuario) return;
        _usuarioEnEdicion = usuario;
        TxtTituloFormulario.Text = "Editar usuario";
        TxtNombre.Text = usuario.Nombre;
        ListaRoles.SelectedItem = usuario.Rol;
        ChkActivo.IsChecked = usuario.Activo;
        TxtEtiquetaPin.Text = "PIN nuevo (déjalo vacío para no cambiarlo)";
        CajaPin.Password = "";
        CajaPinConfirmacion.Password = "";
        Avisos.Limpiar(TxtMensaje);
    }

    private void Nuevo_Click(object boton, RoutedEventArgs evento)
    {
        _usuarioEnEdicion = null;
        TablaUsuarios.SelectedItem = null;
        TxtTituloFormulario.Text = "Nuevo usuario";
        TxtNombre.Text = "";
        ListaRoles.SelectedItem = RolUsuario.Mesero;
        ChkActivo.IsChecked = true;
        TxtEtiquetaPin.Text = "PIN (4 a 6 dígitos)";
        CajaPin.Password = "";
        CajaPinConfirmacion.Password = "";
        Avisos.Limpiar(TxtMensaje);
        TxtNombre.Focus();
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        if (CajaPin.Password != CajaPinConfirmacion.Password)
        {
            Avisos.Error(TxtMensaje, "Los PIN no coinciden.");
            return;
        }

        BtnGuardar.IsEnabled = false;
        try
        {
            var rol = (RolUsuario)ListaRoles.SelectedItem;
            int idGuardado;
            if (_usuarioEnEdicion is null)
            {
                var nuevo = await _usuarios.CrearUsuarioAsync(TxtNombre.Text, CajaPin.Password, rol, Sesion.Usuario!.Id, Sesion.Terminal.Id);
                idGuardado = nuevo.Id;
            }
            else
            {
                await _usuarios.ActualizarUsuarioAsync(_usuarioEnEdicion.Id, TxtNombre.Text, rol, ChkActivo.IsChecked == true,
                    CajaPin.Password, Sesion.Usuario!.Id);
                idGuardado = _usuarioEnEdicion.Id;
            }

            CajaPin.Password = "";
            CajaPinConfirmacion.Password = "";
            await CargarAsync(seleccionarId: idGuardado);
            Avisos.Exito(TxtMensaje, "Usuario guardado.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnGuardar.IsEnabled = true;
        }
    }
}

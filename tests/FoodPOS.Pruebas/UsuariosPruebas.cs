using FoodPOS.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class UsuariosPruebas
{
    private readonly BaseDatosPruebas _bd;

    public UsuariosPruebas(BaseDatosPruebas bd) => _bd = bd;

    [Fact]
    public async Task IniciarSesion_SoloConElPinCorrecto()
    {
        var pin = BaseDatosPruebas.PinUnico();
        var usuario = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Ana"), pin, RolUsuario.Cajero, null);

        var correcto = await _bd.Autenticacion.IniciarSesionAsync(pin, null);
        var incorrecto = await _bd.Autenticacion.IniciarSesionAsync("000000", null);

        Assert.Equal(usuario.Id, correcto?.Id);
        Assert.Null(incorrecto);
    }

    [Fact]
    public async Task PinQueYaUsaOtroUsuario_SeRechaza()
    {
        var pin = BaseDatosPruebas.PinUnico();
        await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Luis"), pin, RolUsuario.Mesero, null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Pedro"), pin, RolUsuario.Mesero, null));
        Assert.Contains("PIN", error.Message);
    }

    [Fact]
    public async Task NoSePuedeQuedarSinAdministradorActivo()
    {
        // Se desactivan todos los usuarios para controlar el escenario.
        await using (var bd = await _bd.Fabrica.CreateDbContextAsync())
            await bd.Usuarios.ExecuteUpdateAsync(u => u.SetProperty(x => x.Activo, false));

        var admin = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Admin"), BaseDatosPruebas.PinUnico(), RolUsuario.Administrador, null);
        var cajero = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Caja"), BaseDatosPruebas.PinUnico(), RolUsuario.Cajero, null);

        // El cajero intenta quitarle el rol al único administrador.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Usuarios.ActualizarUsuarioAsync(admin.Id, admin.Nombre, RolUsuario.Cajero, true, null, cajero.Id));
        Assert.Contains("al menos un Administrador", error.Message);
    }

    [Fact]
    public async Task NadiePuedeDesactivarseASiMismo()
    {
        var admin = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Jefe"), BaseDatosPruebas.PinUnico(), RolUsuario.Administrador, null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Usuarios.ActualizarUsuarioAsync(admin.Id, admin.Nombre, RolUsuario.Administrador, false, null, admin.Id));
    }

    [Fact]
    public async Task ReactivarUsuario_PideUnPinNuevo()
    {
        var admin = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Admin"), BaseDatosPruebas.PinUnico(), RolUsuario.Administrador, null);
        var mesero = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Mesero"), BaseDatosPruebas.PinUnico(), RolUsuario.Mesero, null);
        await _bd.Usuarios.ActualizarUsuarioAsync(mesero.Id, mesero.Nombre, RolUsuario.Mesero, false, null, admin.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Usuarios.ActualizarUsuarioAsync(mesero.Id, mesero.Nombre, RolUsuario.Mesero, true, null, admin.Id));

        var pinNuevo = BaseDatosPruebas.PinUnico();
        await _bd.Usuarios.ActualizarUsuarioAsync(mesero.Id, mesero.Nombre, RolUsuario.Mesero, true, pinNuevo, admin.Id);
        Assert.Equal(mesero.Id, (await _bd.Autenticacion.IniciarSesionAsync(pinNuevo, null))?.Id);
    }
}

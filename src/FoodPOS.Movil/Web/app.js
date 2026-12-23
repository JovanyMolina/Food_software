'use strict';
const ver = id => document.getElementById(id);
const pantallas = ['Cargando', 'Permiso', 'Espera', 'Bloqueado', 'Cerrada', 'Pin', 'Mesas', 'Pedido', 'Menu'];
const deTrabajo = ['Mesas', 'Pedido', 'Menu'];
const dinero = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' });
let actual = 'Cargando', pin = '', ocupado = false;
// Cada consulta del estado lleva un número: si llega tarde una respuesta vieja, se ignora.
let vuelta = 0;
let usuario = null, menu = [], mesa = null, categoria = null, pedidoActual = null;

// Crea un elemento con texto seguro (nunca se usa innerHTML con datos).
function el(etiqueta, propiedades = {}, ...hijos) {
  const elemento = Object.assign(document.createElement(etiqueta), propiedades);
  elemento.append(...hijos.filter(h => h !== null && h !== undefined && h !== false));
  return elemento;
}

async function pedir(ruta, datos) {
  let respuesta;
  try {
    respuesta = await fetch(ruta, datos === undefined ? {} : {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-FoodPOS': '1' },
      body: JSON.stringify(datos),
    });
  } catch {
    ver('sinConexion').hidden = false;
    const error = new Error('No se pudo conectar con la PC servidor. Revisa el Wi-Fi.');
    error.sinRed = true;
    throw error;
  }
  ver('sinConexion').hidden = true;
  const cuerpo = await respuesta.json().catch(() => ({}));
  if (!respuesta.ok) {
    const error = new Error(cuerpo.mensaje || 'No se pudo completar. Inténtalo de nuevo.');
    error.estado = respuesta.status;
    throw error;
  }
  return cuerpo;
}

// Para las pantallas de trabajo: si la sesión terminó, regresa al PIN (el pedido en captura no se pierde).
async function pedirConSesion(ruta, datos) {
  try {
    return await pedir(ruta, datos);
  } catch (error) {
    if (error.estado === 401) actualizar().catch(() => {});
    throw error;
  }
}

function mostrar(nombre) {
  if (nombre === actual) return;
  actual = nombre;
  pantallas.forEach(p => { ver('pantalla' + p).hidden = p !== nombre; });
  document.querySelectorAll('.error').forEach(e => { e.textContent = ''; });
  escribirPin('');
  window.scrollTo(0, 0);
}

async function actualizar() {
  const mia = ++vuelta;
  const estado = await pedir('/api/estado');
  if (mia !== vuelta) return; // mientras tanto pasó algo más nuevo (por ejemplo, cerrar sesión)
  ver('negocio').textContent = estado.negocio;
  const { equipo } = estado;
  usuario = estado.usuario;
  if (!equipo) return mostrar('Permiso');
  if (equipo.estado === 'Pendiente') {
    ver('codigo').textContent = equipo.codigo;
    ver('nombreEspera').textContent = equipo.nombre;
    return mostrar('Espera');
  }
  if (equipo.estado === 'Bloqueado') return mostrar('Bloqueado');
  if (!usuario) return actual === 'Cerrada' ? undefined : mostrar('Pin'); // "Sesión cerrada" se queda hasta que pulsen un botón
  ver('quien').textContent = usuario.nombre + ' · ' + equipo.nombre;
  if (!deTrabajo.includes(actual)) await abrirMesas();
}

// ===================== PIN =====================

function escribirPin(valor) {
  pin = valor;
  ver('puntos').replaceChildren(...Array.from({ length: Math.max(4, pin.length) }, (_, i) =>
    el('i', { className: i < pin.length ? 'lleno' : '' })));
  ver('puntos').setAttribute('aria-label', pin.length + ' dígitos');
  ver('entrar').disabled = ocupado || pin.length < 4;
}

async function entrar() {
  if (ocupado || pin.length < 4) return;
  const error = document.querySelector('#pantallaPin .error');
  ocupado = true;
  ver('entrar').disabled = true;
  error.textContent = '';
  try {
    await pedir('/api/entrar', { pin });
    ocupado = false;
    await actualizar();
  } catch (problema) {
    error.textContent = problema.message;
  } finally {
    ocupado = false;
    escribirPin('');
  }
}

function tocar(tecla) {
  if (ocupado) return;
  document.querySelector('#pantallaPin .error').textContent = '';
  if (tecla === 'Borrar') escribirPin(pin.slice(0, -1));
  else if (pin.length < 6) escribirPin(pin + tecla);
}

for (const tecla of ['1', '2', '3', '4', '5', '6', '7', '8', '9', 'Borrar', '0', 'Entrar']) {
  const boton = el('button', { type: 'button', textContent: tecla });
  if (tecla === 'Entrar') {
    boton.id = 'entrar';
    boton.className = 'principal';
    boton.onclick = entrar;
  } else {
    if (tecla === 'Borrar') boton.className = 'borrar';
    boton.onclick = () => tocar(tecla);
  }
  ver('teclado').append(boton);
}

document.addEventListener('keydown', e => {
  if (actual !== 'Pin' || e.ctrlKey || e.metaKey || e.altKey) return;
  if (/^\d$/.test(e.key)) tocar(e.key);
  else if (e.key === 'Backspace') tocar('Borrar');
  else if (e.key === 'Enter' && e.target.tagName !== 'BUTTON') entrar();
});

// ===================== Mesas =====================

// "M1" → "Mesa M1"; "Mesa 10" se queda igual (no "Mesa Mesa 10").
function nombreMesa(nombre) {
  return /^mesa/i.test(nombre.trim()) ? nombre : 'Mesa ' + nombre;
}

async function abrirMesas() {
  mesa = null;
  mostrar('Mesas');
  await cargarMesas();
}

async function cargarMesas() {
  const mesas = await pedirConSesion('/api/mesas');
  const lista = ver('listaMesas');
  if (mesas.length === 0) {
    lista.replaceChildren(el('p', { className: 'vacio', textContent: 'No hay mesas. Créalas en la PC: Administración → Mesas.' }));
    return;
  }
  const zonas = new Map();
  for (const m of mesas) {
    if (!zonas.has(m.zona)) zonas.set(m.zona, []);
    zonas.get(m.zona).push(m);
  }
  // Igual que en la PC: las mesas sin zona van al final.
  lista.replaceChildren(...[...zonas].sort(([a], [b]) => (a === '') - (b === '')).flatMap(([zona, deLaZona]) => [
    zonas.size > 1 ? el('h2', { className: 'zona', textContent: zona || 'Sin zona' }) : null,
    el('div', { className: 'mesas' }, ...deLaZona.map(m => {
      const enCaptura = leerCarrito(m.id).renglones.reduce((suma, r) => suma + r.cantidad, 0);
      const detalle = m.estado === 'Libre'
        ? (enCaptura ? `${enCaptura} sin enviar` : 'Libre')
        : `${m.mesero ?? ''} · ${dinero.format(m.total ?? 0)}${m.estado === 'PorCobrar' ? ' · por cobrar' : ''}`;
      const boton = el('button', { type: 'button', className: 'mesa ' + m.estado },
        el('b', { textContent: m.nombre }), el('small', { textContent: detalle }));
      boton.setAttribute('aria-label', `${nombreMesa(m.nombre)}, ${detalle}`);
      boton.onclick = () => abrirPedido(m);
      return boton;
    })),
  ].filter(Boolean)));
}

// ===================== Pedido (lo que se captura vive en el teléfono hasta enviarlo) =====================

const nuevaClave = () => Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('');

function leerCarrito(mesaId) {
  try {
    const guardado = JSON.parse(localStorage.getItem('foodpos_mesa_' + mesaId));
    if (guardado && Array.isArray(guardado.renglones)) return guardado;
  } catch { /* dañado: se empieza de nuevo */ }
  return { clave: nuevaClave(), renglones: [] };
}

// Cada cambio genera una clave nueva: así un reintento del MISMO envío no duplica la comanda.
function guardarCarrito(carrito, cambio = true) {
  if (cambio) carrito.clave = nuevaClave();
  if (carrito.renglones.length === 0) localStorage.removeItem('foodpos_mesa_' + mesa.id);
  else localStorage.setItem('foodpos_mesa_' + mesa.id, JSON.stringify(carrito));
}

const importe = r => r.cantidad * (r.precio + r.extras.reduce((suma, x) => suma + x.precio, 0));

async function abrirPedido(m) {
  mesa = m;
  ver('tituloMesa').textContent = nombreMesa(m.nombre);
  ver('datosPedido').textContent = '';
  ver('enCocina').hidden = true;
  ver('accionesPedido').hidden = true;
  pedidoActual = null;
  pintarCarrito();
  mostrar('Pedido');
  try {
    const [{ pedido }] = await Promise.all([pedirConSesion(`/api/mesas/${m.id}/pedido`), cargarMenu()]);
    pintarEnCocina(pedido);
  } catch (error) {
    document.querySelector('#pantallaPedido .error').textContent = error.message;
  }
}

function pintarEnCocina(pedido) {
  pedidoActual = pedido;
  const enCocina = ver('enCocina');
  ver('accionesPedido').hidden = !pedido || !pedido.renglones.some(r => r.estado === 'Enviado');
  if (!pedido || pedido.renglones.length === 0) {
    ver('datosPedido').textContent = pedido ? `Folio ${pedido.folio} · sin productos` : 'Mesa libre: se abre al enviar.';
    enCocina.hidden = true;
    return;
  }
  ver('datosPedido').textContent = `Folio ${pedido.folio} · Atiende ${pedido.mesero} · Total ${dinero.format(pedido.total)}` +
    (pedido.cuentaPedida ? ' · Ya pidió la cuenta' : '');
  ver('pedirCuenta').textContent = pedido.cuentaPedida ? 'Imprimir la cuenta otra vez' : 'Pedir la cuenta';
  const pendientes = pedido.renglones.filter(r => r.estado === 'Pendiente').length;
  enCocina.querySelector('summary').textContent = `Ya en el pedido: ${pedido.renglones.length} productos` +
    (pendientes ? ` (${pendientes} capturados en la PC se enviarán también)` : '');
  enCocina.querySelector('div').replaceChildren(...pedido.renglones.map(r => el('div', { className: 'renglon' },
    el('span', { className: 'que' },
      el('b', { textContent: `${r.cantidad} × ${r.nombre}` }),
      r.extras.length ? el('small', { textContent: r.extras.join(', ') }) : null,
      r.notas ? el('small', { textContent: 'Nota: ' + r.notas }) : null,
      r.estado === 'Pendiente' ? el('small', { textContent: 'Aún no va a cocina' }) : null),
    el('span', { className: 'cuanto', textContent: dinero.format(r.importe) }))));
  enCocina.hidden = false;
}

function pintarCarrito() {
  const carrito = leerCarrito(mesa.id);
  const total = carrito.renglones.reduce((suma, r) => suma + importe(r), 0);
  const piezas = carrito.renglones.reduce((suma, r) => suma + r.cantidad, 0);
  ver('carrito').replaceChildren(...(carrito.renglones.length === 0
    ? [el('p', { className: 'vacio', textContent: 'Nada todavía. Agrega lo que pidió la mesa.' })]
    : carrito.renglones.map((r, indice) => {
        const boton = el('button', { type: 'button', className: 'renglon' },
          el('span', { className: 'que' },
            el('b', { textContent: `${r.cantidad} × ${r.nombre}` }),
            r.extras.length ? el('small', { textContent: r.extras.map(x => x.nombre).join(', ') }) : null,
            r.notas ? el('small', { textContent: 'Nota: ' + r.notas }) : null),
          el('span', { className: 'cuanto', textContent: dinero.format(importe(r)) }));
        boton.onclick = () => abrirProducto(null, indice);
        return boton;
      })));
  ver('enviar').textContent = piezas ? `Enviar a cocina · ${piezas} · ${dinero.format(total)}` : 'Enviar a cocina';
  ver('enviar').disabled = piezas === 0;
  ver('cuentaMenu').textContent = piezas ? `${piezas} por enviar` : '';
}

async function enviar() {
  const carrito = leerCarrito(mesa.id);
  if (carrito.renglones.length === 0 || ocupado) return;
  const error = document.querySelector('#pantallaPedido .error');
  ocupado = true;
  ver('enviar').disabled = true;
  ver('enviar').textContent = 'Enviando…';
  error.textContent = '';
  try {
    const resultado = await pedirConSesion(`/api/mesas/${mesa.id}/enviar`, {
      clave: carrito.clave,
      renglones: carrito.renglones.map(r => ({ productoId: r.productoId, cantidad: r.cantidad, extras: r.extras.map(x => x.id), notas: r.notas })),
    });
    const piezas = carrito.renglones.reduce((suma, r) => suma + r.cantidad, 0);
    localStorage.removeItem('foodpos_mesa_' + mesa.id);
    mostrarResultado(resultado.aviso ? 'Guardado' : 'Enviado a cocina',
      `${nombreMesa(mesa.nombre)}, folio ${resultado.folio}: ${piezas} ` + (piezas === 1 ? 'producto.' : 'productos.'),
      resultado.aviso, () => abrirMesas().catch(() => {}));
  } catch (problema) {
    error.textContent = problema.sinRed
      ? 'Sin conexión: no se sabe si llegó a cocina. Cuando vuelva la señal pulsa Enviar otra vez; no se repetirá.'
      : problema.message;
  } finally {
    ocupado = false;
    if (actual === 'Pedido') pintarCarrito();
  }
}

// ===================== Cuenta y reimpresión =====================

function mostrarResultado(titulo, texto, aviso, alCerrar) {
  ver('tituloResultado').textContent = aviso ? titulo + ', pero revisa' : titulo;
  ver('textoResultado').textContent = texto;
  ver('avisoResultado').textContent = aviso ?? '';
  ver('avisoResultado').hidden = !aviso;
  ver('hojaResultado').showModal();
  if (alCerrar) ver('hojaResultado').addEventListener('close', alCerrar, { once: true });
}

async function accionDePedido(boton, ruta, alTerminar) {
  if (ocupado) return;
  const error = document.querySelector('#pantallaPedido .error');
  ocupado = true;
  boton.disabled = true;
  error.textContent = '';
  try {
    alTerminar(await pedirConSesion(ruta, {}));
  } catch (problema) {
    error.textContent = problema.message;
  } finally {
    ocupado = false;
    boton.disabled = false;
  }
}

ver('pedirCuenta').onclick = () => {
  const sinEnviar = leerCarrito(mesa.id).renglones.reduce((suma, r) => suma + r.cantidad, 0);
  if (sinEnviar && !confirm(`Tienes ${sinEnviar} productos sin enviar a cocina y no saldrán en la cuenta. ¿Pedir la cuenta de todos modos?`)) return;
  accionDePedido(ver('pedirCuenta'), `/api/mesas/${mesa.id}/cuenta`, resultado =>
    mostrarResultado('Cuenta pedida', `${nombreMesa(mesa.nombre)}: la cuenta sale en la impresora de la caja y ahí ya saben que quieren pagar.`,
      resultado.aviso, () => abrirMesas().catch(() => {})));
};

ver('reimprimir').onclick = () => {
  if (!confirm('Se vuelve a imprimir en cocina todo lo que ya se envió de esta mesa, marcado como REIMPRESIÓN. ¿Continuar?')) return;
  accionDePedido(ver('reimprimir'), `/api/mesas/${mesa.id}/reimprimir`, resultado =>
    mostrarResultado('Comanda reimpresa', `${nombreMesa(mesa.nombre)}, folio ${pedidoActual?.folio ?? ''}.`, resultado.aviso));
};

// ===================== Menú =====================

async function cargarMenu() {
  menu = await pedirConSesion('/api/menu');
  if (!menu.some(c => c.nombre === categoria)) categoria = menu[0]?.nombre ?? null;
}

function abrirMenu() {
  ver('buscar').value = '';
  mostrar('Menu');
  pintarMenu();
}

function pintarMenu() {
  const busqueda = ver('buscar').value.trim().toLowerCase();
  const sinAcentos = t => t.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  ver('categorias').hidden = busqueda !== '';
  ver('categorias').replaceChildren(...menu.map(c => {
    const boton = el('button', { type: 'button', textContent: c.nombre });
    boton.setAttribute('aria-pressed', String(c.nombre === categoria));
    boton.onclick = () => { categoria = c.nombre; pintarMenu(); };
    return boton;
  }));
  const productos = busqueda
    ? menu.flatMap(c => c.productos).filter(p => sinAcentos(p.nombre).includes(sinAcentos(busqueda)))
    : (menu.find(c => c.nombre === categoria)?.productos ?? []);
  const carrito = leerCarrito(mesa.id);
  ver('productos').replaceChildren(...(productos.length === 0
    ? [el('p', { className: 'vacio', textContent: menu.length ? 'No hay productos con ese nombre.' : 'El menú está vacío. Captura productos en la PC.' })]
    : productos.map(p => {
        const llevo = carrito.renglones.filter(r => r.productoId === p.id).reduce((s, r) => s + r.cantidad, 0);
        const boton = el('button', { type: 'button', className: 'renglon' },
          el('span', { className: 'que' },
            el('b', { textContent: p.nombre }),
            el('small', { textContent: dinero.format(p.precio) + (p.extras.length ? ' · con extras' : '') }),
            p.agotado ? el('small', { className: 'agotado', textContent: 'Sin existencia en inventario' }) : null),
          llevo ? el('span', { className: 'insignia', textContent: String(llevo) }) : null);
        // Sin extras: un toque agrega uno. Con extras: se abre la ficha para elegirlos.
        boton.onclick = () => (p.extras.length ? abrirProducto(p) : agregarRapido(p));
        return boton;
      })));
}

function agregarRapido(producto) {
  const carrito = leerCarrito(mesa.id);
  const igual = carrito.renglones.find(r => r.productoId === producto.id && r.extras.length === 0 && !r.notas);
  if (igual) igual.cantidad = Math.min(999, igual.cantidad + 1);
  else carrito.renglones.push({ productoId: producto.id, nombre: producto.nombre, precio: producto.precio, cantidad: 1, extras: [], notas: '' });
  guardarCarrito(carrito);
  pintarCarrito();
  pintarMenu();
  burbuja('+1 ' + producto.nombre);
}

let temporizadorBurbuja;
function burbuja(texto) {
  ver('burbuja').textContent = texto;
  ver('burbuja').hidden = false;
  clearTimeout(temporizadorBurbuja);
  temporizadorBurbuja = setTimeout(() => { ver('burbuja').hidden = true; }, 1400);
}

// ===================== Ficha de producto (nuevo o editar uno ya capturado) =====================

let ficha = null;

function abrirProducto(producto, indice = null) {
  const carrito = leerCarrito(mesa.id);
  const renglon = indice === null ? null : carrito.renglones[indice];
  if (renglon) producto = menu.flatMap(c => c.productos).find(p => p.id === renglon.productoId)
    ?? { id: renglon.productoId, nombre: renglon.nombre, precio: renglon.precio, extras: renglon.extras };
  ficha = { producto, indice, cantidad: renglon?.cantidad ?? 1 };

  ver('nombreProducto').textContent = producto.nombre;
  ver('precioProducto').textContent = dinero.format(producto.precio);
  ver('numero').textContent = ficha.cantidad;
  ver('nota').value = renglon?.notas ?? '';
  const elegidos = new Set((renglon?.extras ?? []).map(x => x.id));
  ver('extras').hidden = producto.extras.length === 0;
  ver('extras').querySelector('div').replaceChildren(...producto.extras.map(x =>
    el('label', { className: 'extra' },
      el('input', { type: 'checkbox', value: String(x.id), checked: elegidos.has(x.id) }),
      el('span', { textContent: x.nombre }),
      el('span', { className: 'cuanto', textContent: x.precio ? '+' + dinero.format(x.precio) : '' }))));
  ver('guardarProducto').textContent = renglon ? 'Guardar cambios' : 'Agregar al pedido';
  ver('quitarProducto').hidden = !renglon;
  ver('hojaProducto').showModal();
}

function cambiarCantidad(diferencia) {
  ficha.cantidad = Math.min(999, Math.max(1, ficha.cantidad + diferencia));
  ver('numero').textContent = ficha.cantidad;
}

ver('menos').onclick = () => cambiarCantidad(-1);
ver('mas').onclick = () => cambiarCantidad(1);
ver('cerrarProducto').onclick = () => ver('hojaProducto').close();

ver('formaProducto').onsubmit = () => {
  const carrito = leerCarrito(mesa.id);
  const marcados = [...ver('extras').querySelectorAll('input:checked')].map(c => Number(c.value));
  const renglon = {
    productoId: ficha.producto.id, nombre: ficha.producto.nombre, precio: ficha.producto.precio, cantidad: ficha.cantidad,
    extras: ficha.producto.extras.filter(x => marcados.includes(x.id)).map(x => ({ id: x.id, nombre: x.nombre, precio: x.precio })),
    notas: ver('nota').value.trim(),
  };
  if (ficha.indice === null) carrito.renglones.push(renglon);
  else carrito.renglones[ficha.indice] = renglon;
  guardarCarrito(carrito);
  pintarCarrito();
  if (actual === 'Menu') { pintarMenu(); burbuja(`+${renglon.cantidad} ${renglon.nombre}`); }
};

ver('quitarProducto').onclick = () => {
  const carrito = leerCarrito(mesa.id);
  carrito.renglones.splice(ficha.indice, 1);
  guardarCarrito(carrito);
  ver('hojaProducto').close();
  pintarCarrito();
};

// ===================== Botones generales =====================

ver('formaPermiso').onsubmit = async e => {
  e.preventDefault();
  const boton = e.target.querySelector('button'), error = e.target.querySelector('.error');
  boton.disabled = true;
  error.textContent = '';
  try {
    await pedir('/api/equipo', { nombre: ver('nombreEquipo').value });
    await actualizar();
  } catch (problema) {
    error.textContent = problema.message;
  } finally {
    boton.disabled = false;
  }
};

ver('salir').onclick = async () => {
  if (ocupado) return;
  ocupado = true;
  vuelta++; // una consulta del estado que venía en camino ya no puede regresar a Mesas
  ver('salir').disabled = true;
  try {
    await pedir('/api/salir', {});
    usuario = null;
    mostrar('Cerrada');
  } catch (problema) {
    burbuja('No se cerró la sesión: ' + problema.message);
  } finally {
    ocupado = false;
    ver('salir').disabled = false;
  }
};
ver('entrarDeNuevo').onclick = () => mostrar('Pin');
// Quita la autorización del equipo (desde "Sesión cerrada" o desde la pantalla del PIN).
async function desconectar(boton, error) {
  if (ocupado) return;
  if (!confirm('¿Desconectar este equipo? Para volver a usarlo, un administrador tendrá que autorizarlo otra vez desde la PC.')) return;
  ocupado = true;
  vuelta++;
  boton.disabled = true;
  try {
    await pedir('/api/desconectar', {});
    localStorage.clear(); // pedidos a medias guardados en este teléfono
    mostrar('Permiso');
  } catch (problema) {
    error.textContent = problema.message;
  } finally {
    ocupado = false;
    boton.disabled = false;
  }
}
ver('desconectar').onclick = () => desconectar(ver('desconectar'), document.querySelector('#pantallaCerrada .error'));
ver('desconectarPin').onclick = () => desconectar(ver('desconectarPin'), document.querySelector('#pantallaPin .error'));
ver('volverMesas').onclick = () => abrirMesas().catch(() => {});
ver('agregar').onclick = abrirMenu;
ver('volverPedido').onclick = () => { mostrar('Pedido'); pintarCarrito(); };
ver('enviar').onclick = enviar;
ver('buscar').oninput = pintarMenu;

// Revisa el estado seguido: avanza sola al autorizar el equipo y se cierra sola al bloquearlo.
// En la lista de mesas también refresca quién ocupa cada una.
async function ciclo() {
  const hojaAbierta = ver('hojaProducto').open || ver('hojaResultado').open;
  if (!document.hidden && !ocupado && !hojaAbierta) {
    try {
      await actualizar();
      if (actual === 'Mesas') await cargarMesas();
    } catch { /* se reintenta en la siguiente vuelta */ }
  }
  setTimeout(ciclo, deTrabajo.includes(actual) ? 10000 : 3000);
}
document.addEventListener('visibilitychange', () => { if (!document.hidden) actualizar().catch(() => {}); });

escribirPin('');
ciclo();

'use strict';
const ver = id => document.getElementById(id);
const pantallas = ['Cargando', 'Permiso', 'Espera', 'Bloqueado', 'Pin', 'Inicio'];
let actual = 'Cargando', pin = '', ocupado = false;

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
    throw new Error('No se pudo conectar con la PC servidor.');
  }
  ver('sinConexion').hidden = true;
  const cuerpo = await respuesta.json().catch(() => ({}));
  if (!respuesta.ok) throw new Error(cuerpo.mensaje || 'No se pudo completar. Inténtalo de nuevo.');
  return cuerpo;
}

function mostrar(nombre) {
  if (nombre === actual) return;
  actual = nombre;
  pantallas.forEach(p => { ver('pantalla' + p).hidden = p !== nombre; });
  document.querySelectorAll('.error').forEach(e => { e.textContent = ''; });
  escribirPin('');
}

async function actualizar() {
  const { negocio, equipo, usuario } = await pedir('/api/estado');
  ver('negocio').textContent = negocio;
  if (!equipo) return mostrar('Permiso');
  if (equipo.estado === 'Pendiente') {
    ver('codigo').textContent = equipo.codigo;
    ver('nombreEspera').textContent = equipo.nombre;
    return mostrar('Espera');
  }
  if (equipo.estado === 'Bloqueado') return mostrar('Bloqueado');
  if (!usuario) return mostrar('Pin');
  ver('saludo').textContent = 'Hola, ' + usuario.nombre;
  ver('rol').textContent = usuario.rol + ' en ' + equipo.nombre;
  mostrar('Inicio');
}

// ----- PIN -----

function escribirPin(valor) {
  pin = valor;
  ver('puntos').replaceChildren(...Array.from({ length: Math.max(4, pin.length) }, (_, i) => {
    const punto = document.createElement('i');
    punto.className = i < pin.length ? 'lleno' : '';
    return punto;
  }));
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
  const boton = document.createElement('button');
  boton.type = 'button';
  boton.textContent = tecla;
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

// ----- Permiso y salida -----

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
  try {
    await pedir('/api/salir', {});
    await actualizar();
  } catch { /* el aviso de conexión ya se mostró arriba */ }
};

// Revisa el estado seguido: avanza sola al autorizar el equipo y se cierra sola al bloquearlo.
async function ciclo() {
  if (!document.hidden && !ocupado) {
    try { await actualizar(); } catch { /* se reintenta en la siguiente vuelta */ }
  }
  setTimeout(ciclo, actual === 'Inicio' ? 10000 : 3000);
}
document.addEventListener('visibilitychange', () => { if (!document.hidden) actualizar().catch(() => {}); });

escribirPin('');
ciclo();

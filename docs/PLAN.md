# FoodPOS: plan del proyecto

POS de escritorio para restaurante. Windows, **100% en red local** (sin internet), **varias PCs**
conectadas a un servidor **PostgreSQL** dentro del mismo local.

## Arquitectura

```
          Red local del restaurante (Wi-Fi o cable)
 ┌──────────────────┐   ┌──────────────┐   ┌──────────────┐
 │ PC SERVIDOR      │   │ PC Caja 2    │   │ PC Meseros   │
 │ PostgreSQL 17    │◄──┤ FoodPOS.exe  │   │ FoodPOS.exe  │
 │ + FoodPOS.exe    │◄──┴──────────────┘   └──────┬───────┘
 │ (caja principal) │◄────────────────────────────┘
 └──────────────────┘
```

| Capa | Tecnología |
|---|---|
| UI | C# .NET 8 + WPF (`src/FoodPOS.App`), desarrollo en Visual Studio 2022 |
| Lógica y datos | EF Core 8 + Npgsql (`src/FoodPOS.Data`) |
| Entidades | `src/FoodPOS.Domain` |
| Base de datos | PostgreSQL 17: Docker en desarrollo, servicio de Windows en el restaurante |

### Reglas para varias PCs
- Cada PC se registra como **terminal** (`terminales`) y toda acción queda en la **bitácora** con usuario y terminal.
- **Una sola sesión de caja abierta por caja**: lo garantiza un índice único parcial en la BD.
- Tablas que dos PCs pueden tocar a la vez (productos, mesas, pedidos, sesiones de caja) usan la columna
  `xmin` de PostgreSQL para detectar conflictos (concurrencia optimista).
- El inventario se descuenta bloqueando la fila del producto (`SELECT … FOR UPDATE`): dos ventas
  simultáneas nunca dejan una existencia incorrecta.
- El folio del pedido sale de una secuencia de PostgreSQL (`folio_pedido`), así nunca se repite.
- Las alertas se ven en todas las PCs (cada una consulta cada 20 s). *Mejora futura:* `LISTEN/NOTIFY` para que lleguen al instante.

## Inventario opcional por producto
- En cada producto hay una casilla **"Controlar inventario"**.
  - **Desactivada** (por ejemplo, platillos preparados): se vende sin tocar existencias ni generar alertas.
  - **Activada** (por ejemplo, refrescos o cervezas): se captura la existencia, la **unidad** y el **stock mínimo**.
- Cada venta descuenta la existencia, cada cancelación la regresa y cada compra la suma (`movimientos_inventario`).
- Al llegar al **stock mínimo**, el sistema crea una **alerta**: "Se está acabando X: quedan N".
  Si llega a 0 o menos, el mensaje cambia a "AGOTADO".
- Solo hay **una alerta pendiente por producto**. Se actualiza con cada venta y se cierra sola
  cuando se surte por encima del mínimo. También se puede marcar como "Visto".
- *Por decidir:* ¿se bloquea la venta cuando el producto está agotado? Por ahora se permite y solo se avisa.

## Fases

| # | Fase | Estado |
|---|---|---|
| 1 | Base: solución, PostgreSQL, migraciones, terminales, usuarios, login con PIN, alertas visibles | ✅ Hecho |
| 2 | Catálogo: categorías, productos (con casilla de inventario), modificadores, mesas, usuarios + pruebas automáticas | ✅ Hecho |
| 3 | Caja: una caja por PC, apertura con fondo, entradas y retiros con motivo, Corte X, Corte Z con arqueo a ciegas por denominaciones, historial de cortes | ✅ Hecho |
| 4 | Ventas: salón de mesas, pedidos por mesa, para llevar y domicilio, extras y notas, envío a cocina, cobro con pagos mixtos, descuento y propina, cancelaciones autorizadas por un administrador | ✅ Hecho |
| 5 | Impresión ESC/POS: ticket, cuenta, comanda a cocina (y aviso de cancelación), cortes, apertura del cajón; impresoras de Windows, de red o archivo de prueba, configurables por PC | ✅ Hecho |
| 6 | Reportes de ventas por rango (productos, categorías, día, hora, pago, mesero) con exportación a Excel; búsqueda y reimpresión de tickets; respaldos con `pg_dump` (manual y automático, copia a USB) | ✅ Hecho |
| 7 | Inventario avanzado: insumos con costo promedio, recetas por producto (se descuentan al vender), compras a proveedores, mermas y conteo físico con diferencias | ✅ Hecho |
| 8 | **Celulares y tabletas** para que los meseros tomen pedidos (ver abajo) | Etapas 1 a 4 hechas; falta probar con teléfonos reales |
| 9 | **Facturación electrónica CFDI 4.0** (ver abajo) | Planeado, para más adelante |

## Fase 8: Celulares y tabletas

El mesero toma el pedido en la mesa desde el navegador de su teléfono; el cliente nunca usa el sistema.
El flujo es el mismo de siempre: se envía a cocina y la **comanda sale impresa** en la impresora de la PC servidor.
El cobro, los cortes y las cancelaciones de lo ya enviado se quedan en las PCs.

| Etapa | Contenido | Estado |
|---|---|---|
| 1 | Servidor web local, QR para el personal, autorización de cada equipo y entrada con PIN | ✅ Hecho |
| 2 | Mesas, menú, pedido y envío a cocina con impresión de la comanda | ✅ Hecho |
| 3 | Pedir la cuenta, avisos y reimpresión de comanda | ✅ Hecho |
| 4 | Zona Wi-Fi de la PC cuando no hay router, avisos de red y firewall, pruebas con teléfonos reales | ✅ Hecho; falta la prueba con teléfonos reales |

**Decisiones de la etapa 1**
- El servidor web (`src/FoodPOS.Movil`) corre **dentro de FoodPOS** en la PC elegida; si se cierra el programa, los teléfonos se quedan sin servicio.
- Qué PC atiende y en qué puerto se guarda en `configuraciones` (`movil.servidor`) y se cambia desde la pantalla.
- Los equipos están en `dispositivos_moviles`, separados de `terminales` para que no aparezcan en la lista de cajas. Solo se guarda la huella de su clave.
- La sesión termina con 2 horas sin uso, a las 14 horas, al bloquear el equipo, al desactivar al usuario o al cambiar su PIN.
- Solo se atienden direcciones de red local. La conexión es `http` sin cifrar: hace falta un Wi-Fi del personal separado del de los clientes.
**Decisiones de la etapa 2**
- El pedido se arma **en el teléfono** (se guarda en el navegador) y se manda completo con **Enviar a cocina**.
  En el servidor, `ServicioPedidos.TomarPedidoDeMesaAsync` hace todo en una sola transacción: bloquea la mesa,
  abre el pedido si no tiene, agrega los productos y envía lo pendiente. Si algo falla no queda nada a medias.
- Cada envío lleva una clave al azar; el servidor recuerda las claves recientes (`EnviosRecientes`) y un reintento
  devuelve el resultado del primero. Así un doble toque o un Wi-Fi intermitente no duplican la comanda.
- La comanda se imprime con la impresora de cocina de la PC que atiende a los celulares. Si falla o no hay impresora,
  el pedido queda guardado y el teléfono avisa al mesero.
- Solo pedidos en mesa. Para llevar, domicilio, cobro y cancelaciones siguen en las PCs.

**Decisiones de la etapa 3**
- «Pedir la cuenta» usa el estado de mesa `PorCobrar` (ya existía): `ServicioPedidos.PedirCuentaAsync` lo marca y deja
  registro en la bitácora. Agregar o enviar productos regresa la mesa a `Ocupada`; cambiar de mesa conserva el estado.
- El aviso para caja se consulta cada 10 segundos en la barra de arriba (no lo ven los meseros) y la mesa se pinta de verde.
- Al tomar pedido desde el celular se bloquea primero el pedido y luego la mesa, el mismo orden que el cobro, para que
  un envío y un cobro simultáneos no se traben.
- «Reimprimir comanda» (`ServicioImpresion.ReimprimirComandaAsync`) imprime todo lo enviado y no cancelado, con
  encabezado de reimpresión. No cambia el pedido.

**Decisiones de la etapa 4**
- Lo que se le pide a Windows está en `src/FoodPOS.Movil/Scripts/RedWindows.ps1`, que se copia suelto junto al programa
  para que cualquiera lo pueda leer. Se usa PowerShell de Windows porque la API de la zona Wi-Fi es de Windows (WinRT)
  y usarla desde C# pediría descargar el paquete del SDK de Windows.
- El diagnóstico solo lee: redes conectadas, Firewall (`HNetCfg.FwPolicy2`) y zona Wi-Fi. Se hace al abrir la pantalla
  y con «Revisar de nuevo», no a cada rato.
- La regla «FoodPOS celulares» es por puerto TCP, para todos los perfiles pero **solo desde la subred local**. Así no hace
  falta cambiar el Wi-Fi a red privada (que también necesita administrador) y nada de internet puede entrar.
  Se quitan las reglas que bloquean al programa porque en Windows una regla de bloqueo gana a una de permiso.
  Es la única acción que pide administrador; el instalador podrá crear la misma regla más adelante.
- La zona Wi-Fi necesita que la PC esté conectada a algo (cable o Wi-Fi, aunque sin internet): Windows comparte una
  conexión. Sin ninguna conexión no se puede encender; se avisa y se sugiere conectar la PC a un módem.
- Si se encendió desde FoodPOS, se guarda en `movil.servidor` (`ZonaWifi`) y la PC servidor la revisa cada minuto
  para volver a encenderla (Windows la apaga tras unos minutos sin equipos). Al apagar los celulares se apaga también.
- El QR del Wi-Fi usa el formato `WIFI:T:WPA;S:…;P:…;;`. Para que quepa, el generador de QR llega ahora a la versión 6 (106 bytes).

- Para desarrollo, `"Movil": { "SoloEstaPc": true }` en `appsettings.Local.json` hace que solo responda a esta PC.

## Fase 9: Facturación electrónica (CFDI 4.0), planeada para más adelante

Timbrar es lo **único** que necesita internet. El POS debe seguir vendiendo aunque no haya conexión.

**Cómo funcionará**
1. El cliente pide factura (al pagar o después, dentro del mismo mes).
2. Se capturan sus datos fiscales: RFC, nombre o razón social, código postal, régimen fiscal y uso de CFDI.
   Se guardan en la tabla `clientes_fiscales` para la próxima vez.
3. Se genera el XML del CFDI 4.0 con los conceptos del pedido. Cada producto necesita
   **clave SAT de producto/servicio** y **clave de unidad**, que se agregarán como campos en `productos`.
4. El XML se sella con el **CSD** del negocio (archivos .cer y .key con su contraseña, guardados cifrados en el servidor).
5. Se envía a un **PAC** (proveedor autorizado de timbrado) para obtener el UUID.
6. Se guarda el XML timbrado y se genera el PDF. Se imprime o se envía por correo.

**Si no hay internet:** la factura queda en una **cola de pendientes** (`facturas`, estado `PendienteTimbrar`)
y un proceso la reintenta. La venta no se bloquea.

**Funciones de esta fase**
- Factura individual por pedido.
- **Factura global** al público en general (diaria, semanal o mensual) de las ventas que no se facturaron.
- Cancelación de CFDI con motivo SAT y, si aplica, folio de sustitución.
- Notas de crédito (más adelante).

**Tablas nuevas:** `clientes_fiscales`, `facturas` (uuid, serie, folio, estado, xml, pdf, total, fecha_timbrado),
`factura_pedidos` (relación con los pedidos que incluye) y la configuración fiscal del emisor.

**Antes de empezar esta fase hay que decidir:**
- Qué PAC contratar (todos cobran por timbre).
- Si se factura desde todas las PCs o solo desde la PC servidor.
- Cada cuánto se emite la factura global.

## Hardware
- PC servidor (la más confiable del local, idealmente con UPS) con IP fija en la red.
- PCs de caja o meseros con Windows 10/11 (pantalla táctil recomendada).
- Impresoras térmicas de 80 mm (ticket y cocina) y cajón de dinero.
- Switch o router para la red local. No necesita salida a internet, salvo para facturar más adelante.
- USB o disco externo para respaldos.

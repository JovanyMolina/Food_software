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
| 8 | **Facturación electrónica CFDI 4.0** (ver abajo) | Planeado, para más adelante |

## Fase 8: Facturación electrónica (CFDI 4.0), planeada para más adelante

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

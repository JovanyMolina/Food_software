<p align="center"><img src="docs/logo/kit/foodpos-horizontal.svg" alt="FoodPOS" width="360"></p>

# FoodPOS

**Punto de venta de escritorio para restaurantes.** Funciona en Windows, **100 % en la red local** (no necesita internet) y en **varias PCs a la vez**: varias cajas, meseros que toman pedidos desde otras computadoras y una sola base de datos PostgreSQL en una PC servidor.

![Salón de mesas](docs/captura_salon.png)

## Contenido

1. [Qué hace](#1-qué-hace)
2. [Tecnología y lenguaje](#2-tecnología-y-lenguaje)
3. [Cómo funciona en el restaurante (multicaja)](#3-cómo-funciona-en-el-restaurante-multicaja)
4. [Requisitos](#4-requisitos)
5. [Instalación en el restaurante](#5-instalación-en-el-restaurante)
6. [Uso diario](#6-uso-diario)
7. [Inventario](#7-inventario)
8. [Impresoras](#8-impresoras)
9. [Respaldos](#9-respaldos)
10. [Para programar (desarrollo)](#10-para-programar-desarrollo)
11. [Estructura del código](#11-estructura-del-código)
12. [Estado del proyecto](#12-estado-del-proyecto)

> Los diagramas están en formato **Mermaid**: GitHub los dibuja solos. En Visual Studio o en el Bloc de notas se ven como texto.

---

## 1. Qué hace

| Área | Funciones |
|---|---|
| **Ventas** | Salón de mesas por zonas, pedidos para llevar y a domicilio, extras (modificadores) y notas por platillo, envío a cocina, cobro con varias formas de pago a la vez (efectivo, tarjeta, transferencia), descuento y propina. Para cancelar algo que ya se mandó a cocina se necesita el PIN de un administrador. |
| **Caja** | Una caja por PC. Apertura con fondo inicial, entradas y retiros de efectivo con motivo, **Corte X** (parcial) y **Corte Z** (cierre). El corte es a ciegas: el cajero cuenta los billetes y monedas sin ver nunca cuánto debería haber. El faltante o sobrante solo lo ve el administrador, en el historial de cortes. |
| **Impresión** | Ticket, cuenta, comanda a cocina (y aviso cuando se cancela algo), cortes y apertura del cajón. Funciona con impresoras térmicas USB, de red o compartidas. |
| **Inventario** | Inventario opcional por producto, insumos con recetas que se descuentan al vender, proveedores, compras con costo promedio, mermas, conteo físico y alertas de "se está acabando". |
| **Celulares y tabletas** | El mesero toma el pedido en la mesa desde el navegador de su teléfono, por el Wi-Fi del local y sin internet: elige la mesa, agrega productos con extras y notas, y al pulsar **Enviar a cocina** la comanda sale impresa en la PC servidor. Cada teléfono necesita la autorización del administrador y el PIN del mesero. |
| **Reportes** | Ventas por rango de fechas: productos, categorías, por día y por hora, formas de pago, meseros y tipo de pedido. Se exportan a Excel. Búsqueda y reimpresión de tickets. |
| **Seguridad** | Entrada con PIN (guardado cifrado con BCrypt) y tres roles. Cada acción importante queda en una **bitácora** con usuario, PC y hora. |
| **Respaldos** | Respaldos automáticos y manuales con `pg_dump`, con copia opcional a USB o a otra carpeta. |

### Roles

| Rol | Qué puede hacer |
|---|---|
| **Mesero** | Tomar pedidos, mandarlos a cocina e imprimir la cuenta. No cobra ni ve la caja. |
| **Cajero** | Todo lo del mesero, más cobrar, manejar su caja (apertura, movimientos, cortes) y reimprimir tickets. |
| **Administrador** | Todo, más el menú **Administración**: productos, inventario, usuarios, cajas, reportes, impresoras, respaldos. Su PIN autoriza las cancelaciones. |

---

## 2. Tecnología y lenguaje

| Parte | Tecnología |
|---|---|
| Lenguaje | **C# 12** sobre **.NET 8** |
| Interfaz | **WPF** (Windows Presentation Foundation): pantallas en XAML con su código C# detrás (*code-behind*) |
| Acceso a datos | **Entity Framework Core 8** con **Npgsql** (el conector de PostgreSQL) |
| Base de datos | **PostgreSQL 17** |
| Otras librerías | `EFCore.NamingConventions` (tablas en `snake_case`), `BCrypt.Net-Next` (PINs), `Microsoft.Extensions.Hosting` (configuración e inyección de dependencias) |
| Impresión | Comandos **ESC/POS** generados por el propio programa, sin librerías externas |
| Pruebas | **xUnit**, contra una base de datos PostgreSQL real de pruebas |
| Editor | **Visual Studio 2022 Community** (o `dotnet` desde la terminal) |

**Convención:** todo lo que escribimos nosotros está en español: clases, variables, métodos, tablas y columnas. Solo quedan en inglés las palabras propias de C#, .NET, WPF o Entity Framework (`class`, `async`, `DbContext`, `Click`...) y el sufijo `Async` de los métodos asíncronos, que es la convención de .NET.

---

## 3. Cómo funciona en el restaurante (multicaja)

### La red

Todas las PCs tienen instalado el **mismo programa** (`FoodPOS.exe`). Ninguna PC habla con otra: todas se conectan a la **misma base de datos** en la PC servidor. Por eso lo que captura una PC lo ven las demás.

```mermaid
flowchart LR
    subgraph RED["Red local del restaurante (cable o Wi-Fi, sin internet)"]
        direction LR
        subgraph SRV["PC SERVIDOR (IP fija, ej. 192.168.1.10)"]
            PG[("PostgreSQL 17<br/>base foot_software")]
            APP1["FoodPOS.exe<br/>Caja 1"]
            RESP["Respaldos automáticos<br/>(pg_dump)"]
        end
        APP2["PC Caja 2<br/>FoodPOS.exe"]
        APP3["PC Meseros / Barra<br/>FoodPOS.exe<br/>(sin caja)"]
        APP4["Laptop del dueño<br/>FoodPOS.exe<br/>(reportes)"]
        IMP1["Impresora de tickets<br/>+ cajón"]
        IMP2["Impresora de cocina<br/>(de red o compartida)"]
    end

    APP1 -- "localhost:5432" --> PG
    APP2 -- "192.168.1.10:5432" --> PG
    APP3 -- "192.168.1.10:5432" --> PG
    APP4 -- "192.168.1.10:5432" --> PG
    RESP -.-> PG
    APP1 --> IMP1
    APP2 --> IMP2
    APP3 --> IMP2
```

- **PC servidor:** guarda la base de datos, aplica las actualizaciones de las tablas y hace los respaldos. Además puede usarse como caja normal.
- **PCs con caja:** cada una tiene **su propia caja** (su cajón de dinero) y su propio turno y corte.
- **PCs sin caja** (meseros, barra, oficina): toman pedidos o ven reportes, pero no cobran.

### Cajas, turnos y cobros

```mermaid
flowchart TB
    T1["Terminal: PC Caja 1"] --- C1["Caja 1"]
    T2["Terminal: PC Caja 2"] --- C2["Caja 2"]
    T3["Terminal: PC Meseros"] --- N["(sin caja)"]
    C1 --> S1["Turno abierto<br/>fondo $500"]
    C2 --> S2["Turno abierto<br/>fondo $300"]
    S1 --> P1["Pagos que cobró la Caja 1"]
    S2 --> P2["Pagos que cobró la Caja 2"]
    P1 --> Z1["Corte Z de la Caja 1"]
    P2 --> Z2["Corte Z de la Caja 2"]
```

- Cada PC se registra sola como **terminal** la primera vez que abre el programa, con el nombre de `Terminal:Nombre` o, si está vacío, con el nombre de Windows.
- Una **caja** se asigna a **una sola PC**, y una PC solo puede tener una caja.
- Cada caja tiene **un solo turno abierto a la vez**. Lo garantiza la base de datos con un índice único, así que dos PCs no pueden abrir el mismo turno por error.
- **Cualquier PC puede tomar un pedido, y cualquier caja abierta puede cobrarlo.** El pago queda en el turno de **la caja que cobró**. Por ejemplo, el mesero abre la mesa 4 desde su PC y la Caja 2 la cobra: ese dinero aparece en el corte de la Caja 2.
- Cada caja hace su **Corte X** y su **Corte Z** por separado. Los **reportes de ventas** juntan todas las cajas.

```mermaid
stateDiagram-v2
    [*] --> SinTurno
    SinTurno --> Abierto: Abrir caja (fondo inicial)
    Abierto --> Abierto: Cobros, entradas, retiros, Corte X
    Abierto --> Cerrado: Corte Z (arqueo por denominaciones)
    Cerrado --> SinTurno: Listo para el siguiente turno
```

### Vida de un pedido

```mermaid
sequenceDiagram
    actor M as Mesero (cualquier PC)
    participant BD as PostgreSQL (servidor)
    participant CO as Impresora de cocina
    actor C as Cajero (PC con caja)
    participant TK as Impresora de tickets

    M->>BD: Abre la mesa y agrega platillos (quedan "pendientes")
    M->>BD: Enviar a cocina
    Note over BD: En una sola transacción: renglones "enviados",<br/>se descuenta el inventario y los insumos de las recetas
    M->>CO: Comanda
    M->>TK: Imprimir cuenta (opcional)
    C->>BD: Cobrar (efectivo, tarjeta y/o transferencia)
    Note over BD: El pago se guarda en el turno de la caja que cobra.<br/>La mesa queda libre.
    C->>TK: Ticket y apertura del cajón
```

La PC que hace la acción es la que imprime: la comanda sale por la impresora de cocina configurada en la PC del mesero, y el ticket por la impresora de la caja que cobró.

### ¿Qué pasa cuando dos PCs hacen algo al mismo tiempo?

| Situación | Cómo se resuelve |
|---|---|
| Dos meseros modifican el mismo pedido o la misma mesa | Cada fila lleva una versión (la columna `xmin` de PostgreSQL). Si otra PC guardó antes, la segunda recibe el aviso de que el dato cambió y lo vuelve a cargar. No se pierde ni se pisa nada. |
| Dos cajas venden el último refresco a la vez | El inventario se descuenta bloqueando la fila del producto (`SELECT … FOR UPDATE`). Las ventas esperan su turno y la existencia siempre queda correcta. Se bloquea siempre en el mismo orden, así que dos ventas no se traban entre sí. |
| Dos pedidos se crean en el mismo segundo | El folio sale de una secuencia de PostgreSQL y nunca se repite. |
| Se cae la red a media venta | Cada operación es una transacción: se guarda completa o no se guarda nada. |
| Ver lo que hacen las demás PCs | El salón de mesas se actualiza cada 10 s y las alertas de inventario cada 20 s en todas las PCs. |

---

## 4. Requisitos

### PC servidor

- Windows 10 u 11 de 64 bits.
- **PostgreSQL 17** instalado como servicio de Windows.
- **IP fija** en la red local.
- Recomendado: 8 GB de RAM, disco SSD y un segundo disco o una USB para los respaldos.
- Debe encenderse primero y quedarse prendida mientras el restaurante esté abierto.

### Cada PC (cajas, meseros, oficina)

- Windows 10 u 11 de 64 bits, con 4 GB de RAM como mínimo.
- **.NET 8 Desktop Runtime** y **ASP.NET Core 8 Runtime** (x64), que se descargan gratis de Microsoft. Sin los dos, FoodPOS no abre.
- Conexión a la red local del servidor. Funciona por cable o por Wi-Fi; para las cajas es mejor cable.
- Recomendado: pantalla táctil o de al menos 1366×768.

### Impresoras (opcionales)

- Impresoras térmicas **ESC/POS** de 58 u 80 mm (32 o 48 columnas). Pueden ser USB, de red (puerto 9100) o compartidas por Windows.
- Cajón de dinero conectado a la impresora de tickets (conector RJ11).

### Para programar

- **Visual Studio 2022 Community** con la carga de trabajo "Desarrollo de escritorio de .NET", o el **.NET 8 SDK**.
- PostgreSQL 17. En desarrollo usamos **Docker** (contenedor `postgres-db`) para no tener el servicio siempre encendido.
- Git.

---

## 5. Instalación en el restaurante

### Paso 1: preparar la PC servidor (una sola vez)

1. Instala **PostgreSQL 17** desde postgresql.org (instalador de EDB) y anota la contraseña del usuario `postgres`.
2. Abre **pgAdmin**, cambia la contraseña dentro de [database/crear_base.sql](database/crear_base.sql) y ejecútalo. Crea la base `foot_software` y el usuario `admin`. Usa una contraseña **fuerte** y distinta a la de desarrollo.
3. Para que las demás PCs puedan conectarse:
   - En `C:\Program Files\PostgreSQL\17\data\postgresql.conf` deja `listen_addresses = '*'`.
   - En `pg_hba.conf` agrega la red del local, por ejemplo:
     `host  foot_software  admin  192.168.1.0/24  scram-sha-256`
   - Reinicia el servicio `postgresql-x64-17` y abre el puerto **5432** en el Firewall de Windows **solo para la red privada**.
4. Dale **IP fija** al servidor, por ejemplo `192.168.1.10`.

### Paso 2: instalar en cada PC

Copia la carpeta del programa y crea junto a `FoodPOS.exe` un archivo **`appsettings.Local.json`**. Este archivo tiene la contraseña, así que **nunca se sube a git**:

```json
{
  "BaseDeDatos": {
    "Conexion": "Host=192.168.1.10;Port=5432;Database=foot_software;Username=admin;Password=TU_CLAVE",
    "AplicarMigraciones": false
  },
  "Terminal": { "Nombre": "Caja 2" }
}
```

| Opción | Servidor | Otras PCs |
|---|---|---|
| `Host` | `localhost` | La IP del servidor |
| `AplicarMigraciones` | `true` | `false` |
| `Terminal:Nombre` | Nombre de esa PC, por ejemplo `Caja 1` | Igual: `Caja 2`, `Meseros`... Si se deja vacío, se usa el nombre de Windows. |

`AplicarMigraciones` va en `true` **solo en el servidor**: cuando actualices el programa, esa PC es la única que modifica las tablas. Las tablas se crean solas la primera vez que se abre FoodPOS en el servidor.

### Paso 3: primer arranque

1. Abre FoodPOS en el servidor y crea el **Administrador** (nombre y PIN).
2. En **Administración** captura categorías, productos, mesas y usuarios con sus PINs.
3. En cada PC que va a cobrar, entra a **Caja** como administrador y crea su caja. También se puede desde **Administración → Cajas**.
4. En cada PC configura sus impresoras en **Administración → Impresoras y ticket**.
5. En el servidor activa los respaldos automáticos (ver [Respaldos](#9-respaldos)).

---

## 6. Uso diario

1. **Abrir:** el cajero entra con su PIN → **Caja** → **Abrir caja** con el fondo inicial.
2. **Vender:** en **Ventas** se elige una mesa, *Para llevar* o *Domicilio*. Se agregan los productos con sus extras y notas y se mandan **a cocina**.
3. **Cobrar:** desde la mesa o el pedido se pulsa **Cobrar**. Se elige cómo paga: efectivo, tarjeta, transferencia o combinado, con descuento y propina. Se imprime el ticket y, si hubo efectivo, se abre el cajón.
   - **Con tarjeta:** cobra primero en la terminal del banco. En FoodPOS elige crédito o débito y escribe los 3 o 4 dígitos que vienen en el voucher (nunca se guarda el número completo). Si pagó con celular o reloj, marca la casilla: esos dígitos no son los de la tarjeta física. Salen dos tickets: **CLIENTE** y **COPIA DEL NEGOCIO**, que se engrapa al voucher.
   - **Con transferencia:** FoodPOS muestra la cuenta del negocio (se captura en **Administración → Impresoras y ticket**). El cajero escribe quién transfiere, revisa en el banco que el dinero llegó y marca la casilla; sin eso no se puede cobrar. También salen dos tickets.
   - **Aclaraciones:** en **Tickets** se busca por los 3 o 4 dígitos, por quién transfirió, por monto o por folio.
4. **Durante el turno:** las entradas y los retiros de efectivo se registran con su motivo. El **Corte X** muestra cómo va la caja sin cerrarla; el cajero necesita el PIN de un administrador para verlo.
5. **Cerrar:** con el **Corte Z** se cuentan los billetes y las monedas, se escribe la suma de los vouchers de tarjeta (0 si no hubo) y se puede imprimir el corte. Al cajero solo le aparece lo que contó; el administrador ve también las ventas, el efectivo esperado y la diferencia.
6. **Revisar:** en **Administración → Reportes de ventas** y en **Historial de cortes**.

| Cobro | Corte Z | Productos |
|---|---|---|
| ![Cobro](docs/captura_cobro.png) | ![Corte Z](docs/captura_corte_z.png) | ![Productos](docs/captura_productos.png) |

### Celulares y tabletas

No se instala nada en el teléfono: se usa el navegador, dentro de la red del local y sin internet.

1. En la PC servidor abre **Administración → Celulares y tabletas** y pulsa **Usar esta PC**. Solo una PC atiende a los teléfonos, y FoodPOS debe quedarse **abierto** en ella.
2. Conecta el teléfono al Wi-Fi del local, escanea el **código QR**, escribe un nombre para el equipo y pide permiso.
3. En la PC aparece el equipo con un **código de 4 números**. Si es el mismo que muestra el teléfono, pulsa **Autorizar**.
4. El mesero entra con su PIN de siempre. Tras 5 PIN equivocados seguidos, ese equipo espera 5 minutos.

**Tomar un pedido:** el mesero elige la mesa, toca **Agregar productos** y escoge del menú (un toque agrega uno; si el producto tiene extras se abre su ficha para elegirlos y escribir una nota). Al terminar pulsa **Enviar a cocina**: el pedido se guarda, la mesa se ocupa y la **comanda sale en la impresora de cocina de la PC servidor**. Si la mesa ya tenía pedido, lo nuevo se suma al mismo folio. El cobro, los cortes y las cancelaciones se siguen haciendo en las PCs.

- Lo que el mesero va capturando se guarda en el teléfono hasta enviarlo: no se pierde si se apaga la pantalla o se recarga la página.
- Si se va el Wi-Fi justo al enviar, el mesero puede volver a pulsar **Enviar**: la comanda **no sale repetida**.
- Si la comanda no se puede imprimir, el pedido queda guardado y el teléfono avisa al mesero que vaya a cocina en persona.
- La impresora de cocina se configura en la PC servidor: **Administración → Impresoras y ticket**.

**Pedir la cuenta:** en la mesa, el mesero pulsa **Pedir la cuenta**. La cuenta sale en la impresora de tickets de la PC servidor y la mesa queda **por cobrar**: se pinta de verde en Ventas y arriba, en todas las PCs de caja, aparece el aviso «Mesa M1 pide la cuenta». Si después piden algo más, la mesa vuelve a ocupada. Desde la PC, **Imprimir cuenta** hace lo mismo.

**Reimprimir comanda:** si en cocina se perdió el papel o se atoró la impresora, **Reimprimir comanda** (en el teléfono o en la PC) vuelve a imprimir lo ya enviado, marcado con «REIMPRESIÓN — Ya se había enviado» para que no lo preparen dos veces. Queda en la bitácora.

**Salir en el teléfono:** **Cerrar sesión** termina la sesión del mesero; el equipo sigue autorizado y el siguiente solo escribe su PIN. **Desconectar este equipo** (en «Sesión cerrada» o debajo del teclado del PIN) le quita la autorización: para volver a usarlo, un administrador tiene que autorizarlo otra vez.

Si se pierde un teléfono, selecciónalo y pulsa **Bloquear**: deja de funcionar de inmediato.

**Red de esta PC.** En la misma pantalla, FoodPOS revisa la red de la PC servidor y avisa lo que impide que entren los celulares:

- **Firewall de Windows:** si bloquea a los celulares, pulsa **Permitir celulares en el Firewall**. Windows pide permiso de administrador y se agrega la regla «FoodPOS celulares», que deja entrar por el puerto de FoodPOS **solo a equipos de la misma red** (nunca de internet), aunque Windows tenga el Wi-Fi como red «pública». También quita las reglas que bloquean FoodPOS (por ejemplo, si alguien pulsó «Cancelar» en el aviso de Windows).
- **Zona Wi-Fi de esta PC** (la «zona con cobertura inalámbrica móvil» de Windows): **Encender zona Wi-Fi** crea un Wi-Fi propio de la PC, útil si no hay router o para tener una red **solo del personal**, separada de la de los clientes. Aparece un QR para conectar el teléfono a esa red (sin escribir la clave) y la dirección cambia sola a la de la zona. FoodPOS la vuelve a encender si Windows la apaga. Admite hasta 8 equipos y la PC debe seguir conectada al módem por cable o Wi-Fi (no hace falta internet). El nombre y la clave se cambian con **Cambiar nombre o clave**.
- Las redes de invitados de algunos módems no dejan que los equipos se vean entre sí: usa la red principal o la zona Wi-Fi.

Dale IP fija a la PC servidor (en el router) para que la dirección del QR no cambie.

**Seguridad:** la conexión va sin cifrar (`http`), así que quien esté en el mismo Wi-Fi podría espiarla. Usa un Wi-Fi con contraseña solo para el personal, **distinto al de los clientes**. Nunca abras este puerto a internet en el router.

---

## 7. Inventario

Hay dos formas de llevar inventario y se pueden combinar.

```mermaid
flowchart LR
    PROV["Proveedor"] -->|Compra| INS["Insumos<br/>(carne, tortilla, queso...)"]
    PROV -->|Compra| PROD["Producto con inventario propio<br/>(refresco, cerveza)"]
    INS -->|"Receta: 1 taco = 0.1 kg carne + 2 tortillas"| VENTA["Venta enviada a cocina"]
    PROD -->|"1 a 1"| VENTA
    VENTA -.->|Cancelación: regresa| INS
    INS -->|Merma| BAJA["Desperdicio / caducado"]
    CONTEO["Conteo físico"] -->|Ajusta a lo contado| INS
    CONTEO -->|Ajusta a lo contado| PROD
    INS -->|Llega al mínimo| ALERTA["Alerta en todas las PCs"]
    PROD -->|Llega al mínimo| ALERTA
```

- **Producto con inventario propio** (refrescos, cervezas, postres comprados): se activa la casilla **Controlar inventario** en Productos, con su existencia, unidad y mínimo. Los platillos preparados no la necesitan.
- **Insumos con receta** (platillos):
  - En **Administración → Insumos** se da de alta la materia prima con su unidad, mínimo y costo.
  - En **Productos → Editar receta** se indica cuánto lleva **una** unidad. Ahí mismo se ve el **costo del platillo y su margen**.
  - Al mandar a cocina (o al cobrar lo que no se mandó) se descuentan los insumos; si se cancela, regresan.
- **Proveedores** (Administración → Proveedores): nombre, contacto, teléfono, correo, RFC, notas y cuánto se les ha comprado. También se dan de alta al momento con **+ Nuevo** en Compras. Se desactivan en lugar de borrarse.
- **Compras:** se elige el proveedor (o "Sin proveedor", para compras sueltas como en el mercado). Cada compra suma a la existencia, y el costo del insumo se vuelve el **promedio ponderado** con lo que ya había.
- **Merma** (en Insumos): lo que se desperdició o caducó, siempre con un motivo.
- **Conteo físico:** se escribe lo que realmente hay. Al guardar, la existencia queda en lo contado, y la diferencia y su valor en dinero quedan en el historial.
- **Alertas:** al llegar al mínimo aparece "Se está acabando X" en todas las PCs. Se cierra sola cuando se surte.
- **Una venta nunca se detiene por el inventario.** La existencia puede quedar en negativo y el conteo físico la corrige.
- Cada movimiento (entrada, venta, cancelación, merma, ajuste) queda registrado con usuario, fecha y existencia resultante.

| Insumos | Receta | Proveedores |
|---|---|---|
| ![Insumos](docs/captura_insumos.png) | ![Receta](docs/captura_receta.png) | ![Proveedores](docs/captura_proveedores.png) |

---

## 8. Impresoras

Se configuran **en cada PC** desde **Administración → Impresoras y ticket**. La configuración se guarda en la base de datos, separada por PC.

| Tipo | Cuándo usarlo |
|---|---|
| **Impresora de Windows** | Térmica USB instalada en esa PC, o compartida desde otra (`\\SERVIDOR\Cocina`). |
| **Impresora de red** | Térmica con cable de red: se escribe su IP (puerto 9100). Cualquier PC puede mandarle comandas. |
| **Archivo de prueba** | Guarda cada impresión como `.txt`, para probar sin impresora. |

- Cada PC puede tener una impresora de **tickets** y una de **cocina**, cada una de 32 o 48 columnas.
- El cajón se abre solo al cobrar en efectivo y también con el botón **Abrir cajón** en Caja, lo cual queda en la bitácora.
- En **Categorías** se marca qué va en la comanda de cocina; las bebidas, por ejemplo, pueden no ir.
- Si una impresora falla, la venta **no se detiene**: se muestra un aviso y se puede reimprimir.

![Impresoras](docs/captura_impresoras.png)

---

## 9. Respaldos

Los respaldos los hace **la PC servidor** con el `pg_dump` que viene con PostgreSQL. En el `appsettings.Local.json` **del servidor** agrega:

```json
"Respaldos": {
  "Automatico": true,
  "CadaHoras": 24,
  "Conservar": 30,
  "Carpeta": "D:\\FoodPOS Respaldos",
  "CarpetaCopia": "E:\\Respaldos FoodPOS"
}
```

| Opción | Qué hace |
|---|---|
| `Automatico` | Mientras FoodPOS esté abierto en esa PC, revisa cada 15 minutos y respalda cuando el último respaldo tenga más de `CadaHoras`. |
| `Carpeta` | Dónde se guardan los respaldos. Vacío = `C:\Users\Public\Documents\FoodPOS Respaldos`. Si el servidor tiene un segundo disco, es mejor usarlo. |
| `CarpetaCopia` | Opcional: segunda copia de cada respaldo, por ejemplo una USB o una carpeta de OneDrive. Si la USB no está conectada, el respaldo principal se hace igual y se muestra un aviso. |
| `Conservar` | Cuántos respaldos se guardan. Los más viejos se borran solos. |
| `PgDump` | Solo si `pg_dump.exe` no está en `C:\Program Files\PostgreSQL\<versión>\bin`. Debe ser de la **misma versión o más nueva** que el servidor. |

En **Administración → Respaldos** se ve cuándo fue el último respaldo (en rojo si pasaron más de 2 días), con el botón **Respaldar ahora**.

### Restaurar un respaldo

Restaurar **reemplaza toda la información** por la del respaldo. Antes de hacerlo:

1. Cierra FoodPOS en **todas** las PCs.
2. Haz un respaldo de lo actual, por si acaso.

Luego, en el servidor, abre PowerShell y ejecuta:

```powershell
& "C:\Program Files\PostgreSQL\17\bin\pg_restore.exe" -U admin -h localhost -d foot_software --clean --if-exists "D:\FoodPOS Respaldos\foodpos_foot_software_AAAAMMDD_HHMMSS.backup"
```

Si quieres revisar el respaldo antes sin tocar la base real, crea una base vacía (por ejemplo `foot_software_revision`) y restaura ahí cambiando `-d`.

---

## 10. Para programar (desarrollo)

### Desarrollo vs. restaurante

| | Tu laptop (desarrollo) | Restaurante (producción) |
|---|---|---|
| PostgreSQL | **Docker** (contenedor `postgres-db`, PG 17). Se enciende solo cuando programas. | **Instalación normal** como servicio de Windows. Arranca solo con Windows. |
| Conexión | `Host=localhost` | La IP del servidor (o `localhost` en el servidor) |
| Contraseña | La de desarrollo | Una **fuerte y distinta** |

El programa es el mismo en los dos casos: solo cambia `appsettings.Local.json`. En desarrollo va en `src/FoodPOS.App/`.

### Ejecutar

- **Visual Studio 2022:** abre `FoodPOS.sln`, haz clic derecho en `FoodPOS.App` → *Establecer como proyecto de inicio* y presiona **F5**.
- **Terminal:**
  ```powershell
  dotnet run --project src/FoodPOS.App
  ```

Al primer arranque se crean las tablas y la app pide crear el **Administrador**.

En desarrollo no hay `pg_dump` instalado en Windows. Para hacer respaldos con el del contenedor, agrega a tu `appsettings.Local.json`:

```json
"Respaldos": { "PgDump": "docker", "PgDumpArgumentos": "exec -i -e PGPASSWORD postgres-db pg_dump" }
```

### Consola SQL

```powershell
docker exec -it postgres-db psql -U admin -d foot_software
```

### Pruebas automáticas

```powershell
dotnet test
```

- Son 162 pruebas: celulares, pedidos, cuenta y reimpresión desde el celular, red y Firewall, código QR, caja, ventas, cobro, cancelaciones, inventario, recetas, compras, proveedores, impresión, reportes, respaldos y concurrencia (por ejemplo, 12 ventas simultáneas que comparten un insumo).
- Usan una base **aparte**, `foot_software_pruebas`, que se borra y se vuelve a crear en cada corrida. Por seguridad, solo borran bases cuyo nombre termine en `_pruebas`.
- Toman usuario y contraseña de `src/FoodPOS.App/appsettings.Local.json`.
- En Visual Studio: **Prueba → Explorador de pruebas → Ejecutar todo**.

### Cambiar la base de datos (migraciones)

Cuando cambies una entidad:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add NombreDelCambio --project src/FoodPOS.Data --startup-project src/FoodPOS.Data --output-dir Migraciones
```

Después **compila**. La PC con `AplicarMigraciones: true` aplica el cambio la próxima vez que abra la app.

### Llevar los datos de prueba a otra PC (opcional)

```powershell
docker exec postgres-db pg_dump -U admin -d foot_software -Fc -f /tmp/respaldo.dump
docker cp postgres-db:/tmp/respaldo.dump .\respaldo.dump
# En la otra PC (PostgreSQL normal):  pg_restore -U admin -d foot_software respaldo.dump
```

---

## 11. Estructura del código

La solución está dividida en capas. Cada una solo conoce a las de abajo:

```mermaid
flowchart TB
    APP["<b>FoodPOS.App</b> (WPF)<br/>Pantallas: lo que ve el usuario"]
    MOVIL["<b>FoodPOS.Movil</b><br/>Servidor web local y páginas para celulares"]
    DATA["<b>FoodPOS.Data</b><br/>Servicios (reglas del negocio), ContextoPos,<br/>migraciones e impresión ESC/POS"]
    DOM["<b>FoodPOS.Domain</b><br/>Entidades y enumeraciones (sin dependencias)"]
    PG[("PostgreSQL")]
    TEST["<b>FoodPOS.Pruebas</b> (xUnit)"]
    APP --> MOVIL --> DATA
    APP --> DATA --> DOM
    DATA --> PG
    TEST --> DATA
    TEST --> MOVIL
```

Las pantallas **no tienen reglas del negocio**: solo leen lo que escribe el usuario y llaman a un servicio, por ejemplo `ServicioPedidos.CobrarAsync(...)`. Los servicios validan, abren la transacción y guardan. Por eso las reglas se pueden probar sin abrir ventanas.

```
FoodPOS.sln                    Se abre con Visual Studio 2022
src/
  FoodPOS.Domain/
    Entidades/                 Usuarios, Catalogo, Caja, Pedidos, Inventario, Insumos,
                               Dispositivos
    Enumeraciones.cs           Roles, estados de mesa y pedido, formas de pago...
  FoodPOS.Data/
    ContextoPos.cs             Tablas, índices y reglas de la base de datos (EF Core)
    Migraciones/               Historial de cambios de la base de datos
    Servicios/                 Autenticacion, Terminales, Usuarios, Catalogo, Mesas,
                               Caja, Pedidos, Inventario, Insumos, Compras,
                               Proveedores, Reportes, Respaldos, Configuracion,
                               Dispositivos
    Impresion/                 Plantillas de ticket/comanda/corte, ESC/POS y envío
  FoodPOS.Movil/
    ServidorMovil.cs           Servidor web para celulares (solo red local)
    SesionesMoviles.cs         Quién está usando cada celular
    CodigoQr.cs, RedLocal.cs   Código QR y dirección de la PC
    RedWindows.cs              Avisos de red, Firewall y zona Wi-Fi
    Scripts/RedWindows.ps1     Lo que se le pide a Windows (se puede leer)
    Web/                       Página que se ve en el teléfono
  FoodPOS.App/
    App.xaml.cs                Arranque: configuración, servicios, migraciones, respaldos
    Vistas/                    Inicio de sesión, ventana principal y menú
      Ventas/                  Salón, pedido, cobro, autorización, cliente
      Cobro/                   Caja, Corte Z, reporte de corte, tickets
      Administracion/          Productos, categorías, insumos, recetas, compras,
                               proveedores, conteo, mesas, usuarios, cajas,
                               reportes, cortes, impresoras, celulares, respaldos
    appsettings.json           Valores por defecto (sin contraseñas)
    appsettings.Local.json     Conexión y contraseña de ESTA PC (no se sube a git)
tests/FoodPOS.Pruebas/         Pruebas automáticas
database/                      crear_base.sql y el esquema en SQL
docs/                          PLAN.md y capturas de pantalla
```

### Base de datos (tablas principales)

```mermaid
erDiagram
    TERMINALES ||--o| CAJAS : "tiene"
    CAJAS ||--o{ SESIONES_CAJA : "turnos"
    SESIONES_CAJA ||--o{ PAGOS : "cobró"
    SESIONES_CAJA ||--o{ MOVIMIENTOS_CAJA : "entradas y retiros"
    MESAS ||--o{ PEDIDOS : "tiene"
    PEDIDOS ||--o{ PEDIDO_DETALLES : "renglones"
    PEDIDOS ||--o{ PAGOS : "se paga con"
    CATEGORIAS ||--o{ PRODUCTOS : "agrupa"
    PRODUCTOS ||--o{ PEDIDO_DETALLES : "se vende en"
    PRODUCTOS ||--o{ RECETA_RENGLONES : "receta"
    INSUMOS ||--o{ RECETA_RENGLONES : "se usa en"
    INSUMOS ||--o{ MOVIMIENTOS_INSUMO : "kardex"
    PROVEEDORES ||--o{ COMPRAS : "surte"
    COMPRAS ||--o{ COMPRA_RENGLONES : "renglones"
    USUARIOS ||--o{ PEDIDOS : "atiende"
    USUARIOS ||--o{ BITACORAS : "acciones"
    USUARIOS ||--o{ DISPOSITIVOS_MOVILES : "autoriza"
```

---

## 12. Estado del proyecto

| # | Fase | Estado |
|---|---|---|
| 1 | Base: PostgreSQL, migraciones, terminales, usuarios, login con PIN, alertas | ✅ |
| 2 | Catálogo: categorías, productos, modificadores, mesas, usuarios | ✅ |
| 3 | Caja: apertura, movimientos, Corte X y Z con arqueo, historial | ✅ |
| 4 | Ventas: salón, pedidos, cocina, cobro mixto, cancelaciones autorizadas | ✅ |
| 5 | Impresión ESC/POS: ticket, cuenta, comanda, cortes, cajón | ✅ |
| 6 | Reportes, reimpresión de tickets y respaldos | ✅ |
| 7 | Inventario avanzado: insumos, recetas, proveedores, compras, mermas, conteo | ✅ |
| 8 | Celulares y tabletas para meseros (4 etapas) | ✅ Hecho (probado con un teléfono real) |
| 9 | Facturación electrónica CFDI 4.0 (la única parte que usará internet) | Planeado |

El detalle de cada fase y el diseño de la facturación están en [docs/PLAN.md](docs/PLAN.md).

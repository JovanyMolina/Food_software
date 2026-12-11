# FoodPOS

POS de escritorio para restaurante: Windows, PostgreSQL y varias PCs en red local.
El plan completo está en [docs/PLAN.md](docs/PLAN.md).

## Estructura

```
FoodPOS.sln          Ábrelo con Visual Studio 2022
src/FoodPOS.Domain   Entidades (Usuario, Producto, SesionCaja...) y enumeraciones
src/FoodPOS.Data     ContextoPos (PostgreSQL), migraciones y servicios:
                     ServicioAutenticacion, ServicioTerminales, ServicioInventario
src/FoodPOS.App      Aplicación WPF: VentanaInicioSesion, VentanaCrearAdmin, VentanaPrincipal
database/            crear_base.sql y esquema_inicial.sql (SQL generado de las migraciones)
```

**Convención:** todo lo que escribimos nosotros va en español (clases, variables, tablas, columnas).
Solo quedan en inglés las palabras propias de C#, .NET, WPF o Entity Framework (`class`, `async`, `OnStartup`,
`DbContext`, `Click`...) y el sufijo `Async` de los métodos asíncronos, porque es la convención de .NET.

## Desarrollo vs. instalación en el restaurante

| | Tu laptop (desarrollo) | Restaurante (producción) |
|---|---|---|
| PostgreSQL | **Docker** (contenedor `postgres-db`, PG 17). Lo enciendes solo cuando programas. | **Instalación normal** de PostgreSQL 17 como servicio de Windows en la PC servidor. Arranca solo con Windows. |
| Conexión | `Host=localhost` | `Host=IP_DEL_SERVIDOR` en las PCs cliente, `localhost` en el servidor |
| Contraseña | La de desarrollo | Una contraseña **fuerte y distinta** |

La aplicación es la misma en los dos casos: solo cambia `appsettings.Local.json`.
Las tablas se crean solas la primera vez que abres la app en el servidor.

### Consola SQL en desarrollo
```powershell
docker exec -it postgres-db psql -U admin -d foot_software
```

### Llevar los datos de prueba a otra PC (opcional)
```powershell
docker exec postgres-db pg_dump -U admin -d foot_software -Fc -f /tmp/respaldo.dump
docker cp postgres-db:/tmp/respaldo.dump .\respaldo.dump
# En la otra PC (PostgreSQL normal):  pg_restore -U admin -d foot_software respaldo.dump
```

## 1. Preparar la PC servidor del restaurante (una sola vez)

1. Instala **PostgreSQL 17** desde postgresql.org (instalador de EDB). Anota la contraseña del usuario `postgres`.
2. Abre **pgAdmin**, edita la contraseña dentro de [database/crear_base.sql](database/crear_base.sql) y ejecútalo.
3. Para que las demás PCs se conecten:
   - En `C:\Program Files\PostgreSQL\17\data\postgresql.conf` deja `listen_addresses = '*'`.
   - En `pg_hba.conf` agrega la red del local, por ejemplo:
     `host  foot_software  admin  192.168.1.0/24  scram-sha-256`
   - Reinicia el servicio `postgresql-x64-17` y abre el puerto **5432** en el Firewall de Windows **solo para la red privada**.
4. Dale **IP fija** al servidor, por ejemplo `192.168.1.10`.

## 2. Configurar cada PC

Crea `appsettings.Local.json` junto a `FoodPOS.exe` (en desarrollo: `src/FoodPOS.App/`). Este archivo no se sube a git:

```json
{
  "BaseDeDatos": {
    "Conexion": "Host=192.168.1.10;Port=5432;Database=foot_software;Username=admin;Password=TU_CLAVE",
    "AplicarMigraciones": false
  },
  "Terminal": { "Nombre": "Caja 1" }
}
```

- `Host`: usa `localhost` en el servidor y la IP del servidor en las demás PCs.
- `Terminal:Nombre`: si se deja vacío, se usa el nombre de Windows de la PC.
- `AplicarMigraciones`: ponlo en `true` **solo en el servidor**. Así, al actualizar la app, solo esa PC modifica las tablas.
- **Caja**: cada PC que cobra necesita su caja. La primera vez que el administrador entra a **Caja** en esa PC, puede crearla ahí mismo. También se puede asignar desde **Administración → Cajas**. Una PC solo puede tener una caja. Las PCs de meseros no la necesitan.
- **Ventas**: cualquier PC puede tomar pedidos. Para **cobrar**, la PC necesita su caja abierta y el usuario debe ser Cajero o Administrador. Lo que ya se envió a cocina solo se cancela con el PIN de un administrador.
- **Impresoras**: se configuran en cada PC desde **Administración → Impresoras y ticket** (se guardan en la base de datos, por PC). Tipos:
  - *Impresora de Windows*: térmica USB instalada en esa PC, o compartida desde otra (`\\SERVIDOR\Cocina`).
  - *Impresora de red*: térmica con cable de red; se escribe su IP (puerto 9100).
  - *Archivo de prueba*: guarda cada impresión como `.txt`, para probar sin impresora.
  - El cajón de dinero va conectado a la impresora de tickets. En **Categorías** se marca qué va en la comanda de cocina (por ejemplo, las bebidas pueden no ir).
- **Inventario** (hay dos formas y se pueden combinar):
  - *Producto con inventario propio* (refrescos, cervezas, postres comprados): casilla **Controlar inventario** en Productos.
  - *Insumos con receta* (platillos): en **Administración → Insumos** se da de alta la materia prima (carne, tortilla, queso…) con su unidad, mínimo y costo. En **Productos → Editar receta** se dice cuánto lleva UNA unidad, y ahí se ve su costo y su margen. Al mandar a cocina (o al cobrar) se descuentan los insumos; si se cancela, regresan. La existencia puede quedar en negativo: una venta nunca se detiene por el inventario.
  - **Compras**: cada compra a un proveedor suma a la existencia. El costo de cada insumo se vuelve el promedio ponderado con lo que ya había.
  - **Merma** (en Insumos): lo que se desperdició o caducó, siempre con un motivo.
  - **Conteo físico**: se escribe lo que realmente hay. Al guardar, cada existencia queda en lo contado y la diferencia, con su valor en dinero, queda guardada en el historial.
  - Los insumos también generan alertas cuando llegan a su mínimo.
- **Reportes y tickets**:
  - **Administración → Reportes de ventas** muestra cualquier rango de fechas: productos, categorías, por día, por hora, formas de pago, meseros y tipo de pedido. **Exportar a Excel** guarda todo en un `.csv`.
  - El menú **Tickets** (Cajero y Administrador) busca tickets por fecha o folio y los **reimprime** con la marca "REIMPRESIÓN". Cada reimpresión queda en la bitácora.

## Respaldos

Los respaldos los hace **la PC servidor**, con el `pg_dump` que viene con PostgreSQL. En el `appsettings.Local.json` **del servidor** agrega:

```json
"Respaldos": {
  "Automatico": true,
  "CadaHoras": 24,
  "Conservar": 30,
  "Carpeta": "D:\\FoodPOS Respaldos",
  "CarpetaCopia": "E:\\Respaldos FoodPOS"
}
```

- `Automatico`: mientras FoodPOS esté abierto en esa PC, revisa cada 15 minutos y respalda cuando el último tenga más de `CadaHoras`.
- `Carpeta`: si se deja vacío, se usa `C:\Users\Public\Documents\FoodPOS Respaldos`. Si el servidor tiene un segundo disco, es mejor usarlo.
- `CarpetaCopia` (opcional): segunda copia de cada respaldo, por ejemplo una USB o una carpeta de OneDrive. Si la USB no está conectada, el respaldo principal se hace de todos modos y se muestra un aviso.
- `Conservar`: cuántos respaldos se guardan. Los más viejos se borran solos.
- `PgDump`: solo si `pg_dump.exe` no está en `C:\Program Files\PostgreSQL\<versión>\bin`. Debe ser de la **misma versión o más nueva** que el servidor.
- En **Administración → Respaldos** se ve cuándo fue el último respaldo (en rojo si pasaron más de 2 días), con el botón **Respaldar ahora**.

**En desarrollo (Docker)** no hay `pg_dump` instalado en Windows. Para usar el del contenedor, agrega en tu `appsettings.Local.json`:

```json
"Respaldos": { "PgDump": "docker", "PgDumpArgumentos": "exec -i -e PGPASSWORD postgres-db pg_dump" }
```

### Restaurar un respaldo

Restaurar **reemplaza toda la información** por la del respaldo. Antes de hacerlo:

1. Cierra FoodPOS en **todas** las PCs.
2. Haz un respaldo de lo actual, por si acaso.

Luego, en el servidor, abre PowerShell y ejecuta:

```powershell
& "C:\Program Files\PostgreSQL\17\bin\pg_restore.exe" -U admin -h localhost -d foot_software --clean --if-exists "D:\FoodPOS Respaldos\foodpos_foot_software_AAAAMMDD_HHMMSS.backup"
```

Si quieres revisarlo primero sin tocar la base real, crea una base vacía (por ejemplo `foot_software_revision`) y restaura ahí cambiando `-d`.

## 3. Ejecutar (desarrollo)

- **Visual Studio 2022:** abre `FoodPOS.sln`, clic derecho en `FoodPOS.App` → *Establecer como proyecto de inicio* → **F5**.
- **Terminal:**
  ```powershell
  dotnet run --project src/FoodPOS.App
  ```

Al primer arranque se crean las tablas y la app pide crear el **Administrador** (nombre y PIN).

## Pruebas automáticas

```powershell
dotnet test
```
- Usan una base **aparte**, `foot_software_pruebas`, en el mismo servidor. Se borra y se vuelve a crear en cada corrida, y por seguridad solo borran bases cuyo nombre termine en `_pruebas`.
- Toman usuario y contraseña de `src/FoodPOS.App/appsettings.Local.json`.
- En Visual Studio: menú **Prueba → Explorador de pruebas → Ejecutar todo**.

## Migraciones (cuando cambien las entidades)

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add NombreDelCambio --project src/FoodPOS.Data --startup-project src/FoodPOS.Data --output-dir Migraciones
```
Después **compila** la solución: la app aplica la migración nueva al abrir en la PC servidor.

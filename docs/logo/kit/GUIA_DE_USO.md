# FoodPOS — Guía de uso del logo

**Idea:** un ticket de comanda recién cortado, con la **F** calada en negativo. Habla del día a día del punto de venta (comandas, tickets, caja) sin caer en cubiertos ni gorros de chef.

![Logo horizontal](foodpos-horizontal.png)

## Archivos

| Uso | Archivo |
|---|---|
| Logo principal (fondo claro) | `foodpos-horizontal.svg` / `.png` |
| Logo sobre fondo oscuro | `foodpos-horizontal-oscuro.svg` / `.png` |
| Logo vertical | `foodpos-vertical.svg`, `foodpos-vertical-oscuro.svg` |
| Solo el símbolo | `foodpos-simbolo.svg` / `.png` |
| Símbolo para tamaños chicos (menos de 32 px) | `foodpos-simbolo-chico.svg` |
| Solo la palabra | `foodpos-palabra.svg` |
| Una tinta (negro / blanco / carbón) | `*-black.svg`, `*-white.svg`, `foodpos-simbolo-mono-1e1f24.svg` |
| Ícono de la app de Windows | `foodpos.ico` (16 a 256 px) |
| Ícono con fondo (tienda, accesos directos) | `foodpos-simbolo-app-icon.svg` / `-512.png` |
| Web | `favicon.ico`, `favicon.svg`, `favicon-16/32/48.png`, `apple-touch-icon.png`, `icon-192/512.png`, `maskable-512.png`, `site.webmanifest`, `head-snippet.html` |
| Presentación con ejemplos de uso | `presentacion.html`, `presentacion/slide-*.png` |

## Colores

| Nombre | HEX | RGB | CMYK (aprox.) | Uso |
|---|---|---|---|---|
| Naranja comanda | `#E8833A` | 232 131 58 | 0 44 75 9 | Símbolo, acentos (es el `Acento` de la app) |
| Carbón | `#1E1F24` | 30 31 36 | 17 14 0 86 | Palabra FoodPOS, fondos oscuros (es el `Fondo` de la app) |
| Blanco | `#FFFFFF` | 255 255 255 | 0 0 0 0 | Palabra sobre fondo oscuro |

- El naranja **no** sirve para texto chico sobre blanco (poco contraste). Para texto usa carbón.
- Para el **ticket térmico** usa la versión negra a una tinta (`foodpos-horizontal-black.svg` o `foodpos-simbolo-black.svg`).

## Espacio libre y tamaños mínimos

- **Espacio libre:** deja alrededor del logo, como mínimo, el alto del brazo superior de la F (unidad **x**). No pongas texto ni bordes dentro de ese margen.
- **Símbolo:** mínimo 16 px. Por debajo de 32 px usa `foodpos-simbolo-chico.svg` (dientes más grandes, F más gruesa).
- **Logo horizontal:** mínimo 120 px de ancho en pantalla o 30 mm impreso.

## Fondos

- Fondo claro: símbolo naranja + palabra carbón (versión principal).
- Fondo oscuro (como la app): símbolo naranja + palabra blanca.
- Fondo naranja o foto: versión blanca a una tinta.

## No hacer

- No cambiar los colores ni agregar degradados o sombras.
- No estirar, inclinar ni rotar el logo.
- No rellenar la F: el hueco es parte del logo y debe dejar ver el fondo.
- No reescribir "FoodPOS" con otra fuente: la palabra está dibujada a mano en trazos.
- No poner el símbolo naranja sobre fondo naranja.

## Notas

- La palabra **FoodPOS** está construida con trazos redondeados; no depende de ninguna fuente instalada.
- Antes de registrar la marca conviene hacer una búsqueda en el IMPI y una búsqueda inversa de imágenes; este diseño no incluye esa revisión legal.

<h1 align="center">Wild Guns Reloaded</h1>
<p align="center"><strong>Port por Dani · R36S</strong><br>PC · v4 · ≈ 52,4 FPS estimados</p>
<p align="center">
  <a href="https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases/tag/r36s-2026-12-28"><img src="wild-guns-reloaded.webp" width="760" alt="Wild Guns Reloaded · Dani"></a>
</p>
<p align="center">
  <a href="https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases/download/r36s-2026-12-28/wild-guns-reloaded-r36s.zip"><img src="https://img.shields.io/badge/Descargar_port-ZIP-c81f35?style=for-the-badge" alt="Descargar port en ZIP"></a>
  <a href="https://riosporteador124.github.io/ports-by-dani/#ports"><img src="https://img.shields.io/badge/Ports_by_Dani-Catálogo-24292f?style=for-the-badge" alt="Catálogo de Ports by Dani"></a>
</p>
<p align="center"><a href="#instalación">Instalación</a> · <a href="#controles">Controles</a> · <a href="#ayuda">Ayuda</a> · <a href="https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases/tag/r36s-2026-12-28">Ver release</a></p>

**Sistemas compatibles según Dani** · dArkOSClone · ArkOSClone · dArkOSRE · dArkOSEN · DavOS

[SHA-256](SHA256SUMS.txt)

[Rendimiento](#rendimiento) · [Licencia MIT](LICENSE)

**v4 · Pantalla completa · Paquete del 28 de diciembre de 2026** · [Versión anterior](https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases/tag/r36s-2026-12-23)

PortCompat contempla **DavOS**, ArkOSClone, dArkOSClone, dArkOS RE y dArkOS EN. La compatibilidad depende del kernel y del controlador gráfico. Falta validar esta entrega en todos los equipos. Dani registró pruebas anteriores en dArkOS RE, dArkOSClone, dArkOS EN y ArkOSClone. La instalación completa de este paquete sigue pendiente de prueba física.

Adquiere [Wild Guns Reloaded en Steam](https://store.steampowered.com/app/585910/Wild_Guns_Reloaded/). Necesitas tu propia copia original. El ZIP del port no incluye el juego.

**Versión requerida** · Windows x86 · Unity 5.5.0f3 Mono

> **Guarda los originales fuera de `gamedata/` y respalda tus partidas.** Tanto en Windows como en consola, el preparador elimina las copias utilizadas después de verificar la instalación. Si falla o se cancela, conserva los archivos para reanudar. Consulta `reports/source-cleanup.json` en la carpeta del port.

## Código del port

[Explorar el código en GitHub](src/) · [Wild Guns Reloaded.sh](src/Wild%20Guns%20Reloaded.sh)

Las herramientas de Python preparan los recursos y shaders de Unity. Los archivos C# adaptan el modo local y los controles.

- [portcompat.sh](src/wildgunsreload/compat/portcompat.sh)
- [LocalPlatform.cs](src/wildgunsreload/source/LocalPlatform.cs)
- [unity55_shaders.py](src/wildgunsreload/tools/unity55_shaders.py)
- [preparar.py](src/wildgunsreload/tools/preparar.py)
- [port_clocks.py](src/wildgunsreload/port_clocks.py)

La carpeta `src/` reúne los archivos de código disponibles en el paquete de distribución. Es una publicación parcial. Faltan componentes para recompilar el port completo desde cero. Para jugar, descarga el ZIP de [Releases](https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases/latest) y usa tu propia copia del juego.

## Instalación

1. Extrae wild-guns-reloaded-r36s.zip en ports/ de la microSD. Deja Wild Guns Reloaded.sh junto a wildgunsreload/.
2. En ports/wildgunsreload/gamedata/ coloca los datos de tu copia original. Copia una sola carpeta WildGunsReloaded_Data o un ZIP, RAR o 7Z que la contenga.
3. Reserva 1,2 GB adicionales. Conecta la consola a Internet para obtener los módulos oficiales de Unity durante el primer inicio.
4. Abre Ports → Wild Guns Reloaded y espera a que termine la preparación. Si la cancelas, abre el port de nuevo para continuar.

### Preparación en Windows y actualización

En Windows x64, ejecuta `wildgunsreload/Preparar en Windows.cmd`. Copia la carpeta preparada con `game/` y el lanzador a Ports. Si ya usabas el port, respalda `wildgunsreload/game/data/` antes de extraer encima. En el primer arranque se actualiza `wildguns.apk` a v4. La imagen llena el panel y puede verse estirada si cambia la proporción.

### Preparación sin conexión

Coloca en `gamedata/` el módulo oficial de Unity de esta versión antes de abrir el port.

- `UnitySetup-Android-Support-for-Editor-5.5.0f3.exe`

### Comprobación de archivos

Si elegiste la carpeta sin comprimir, comprueba que existe esta ruta.

- `ports/wildgunsreload/gamedata/WildGunsReloaded_Data/Managed/Assembly-CSharp.dll`

## Controles

Las letras corresponden al mando Xbox del manual de PC. Guíate por la posición del botón si la serigrafía de tu consola es distinta.

| Control | Acción |
| --- | --- |
| Cruceta o stick izquierdo | Mover al personaje y apuntar en ocho direcciones. |
| X · izquierda | Mantén para disparar. A corta distancia puedes golpear al enemigo. |
| X varias veces | Pulsa rápidamente para lanzar el lazo. |
| A · abajo | Saltar. Pulsa otra vez en el aire para hacer un doble salto. |
| A mientras disparas | Rodar para esquivar. |
| Y · arriba | Usar el ataque especial. |
| R3 · pulsa el stick derecho | Mostrar u ocultar los FPS. El contador empieza oculto. |
| Select + Start | Cancelar la preparación o salir del juego. |

### Práctica en Carson City

1. Mantén el disparo y mueve la mira en diagonal. Suelta el disparo para volver a desplazarte.
2. Prueba el lazo con pulsaciones cortas y dispara mientras el enemigo está inmovilizado.
3. Para esquivar sin saltar, empieza a disparar antes de pulsar el botón inferior.

[Manual original de PC en Steam (PDF)](https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/585910/manuals/WGR_Manual_EN.pdf)

## Rendimiento

Mediciones de la revisión v4 anteriores al ajuste de pantalla completa. Durante las cargas se observaron caídas breves de 1,1 a 1,4 segundos.

| Escena | FPS registrados |
| --- | --- |
| Carson City 1-1 | 55,2 · entre 44,8 y 56,9 con explosiones |
| Primer jefe | 56,8 |
| Fase 2 | 58,5–59,7 |
| Fase 3 | 59,1 |
| Fase 6-2 | 37,3 |
| Jefe de la fase 6 | 39 |
| Jefe final | 60,2 |

## Cómo se adaptó

El port prepara los recursos de Unity para Linux ARM64 con cargador ARMv7, SDL2 y OpenGL ES 3. La imagen ocupa todo el panel y conserva el encuadre. El modo local guarda partidas y clasificaciones en game/data.

El port traduce las entradas del mando a las acciones del juego. El progreso y las clasificaciones se guardan en la microSD.

## Ayuda

### ¿Cómo conservo mis partidas?

Antes de actualizar, copia ports/wildgunsreload/game/data/ al PC. Conserva esa carpeta al instalar una versión nueva.

### ¿Por qué desaparecieron los originales?

Si gamedata queda vacía después de una preparación correcta, abre el juego desde Ports. Solo necesitas volver a copiar los originales para reinstalar.

### ¿Qué reviso si falla la preparación?

Si no reconoce los datos, deja una sola copia de WildGunsReloaded_Data. Si usas un archivo comprimido, comprueba que contiene esa carpeta y retira la copia extraída de gamedata.

### ¿Dónde encuentro el registro?

Si regresa al menú, revisa ports/wildgunsreload/log.txt antes de volver a abrirlo. Compara la versión con wildgunsreload/VERSION REQUERIDA.txt. Al informar de un error, indica tu sistema, en qué paso ocurrió y el último mensaje del registro.

## Contribuidores

- **[Dani](https://github.com/Riosporteador124)** · Autor de la adaptación.
- **ChatGPT y Gemini** · Herramientas de IA de apoyo al proyecto PortsDani.

## Licencia

[Avisos de componentes de terceros](avisos/)

La [licencia MIT](LICENSE) cubre el código original y la documentación de Dani. El juego, sus recursos, las marcas y los componentes de terceros conservan sus propias condiciones.

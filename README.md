# Wild Guns Reloaded · R36S

![Wild Guns Reloaded · Dani](wild-guns-reloaded.webp)

**[Descargar wild-guns-reloaded-r36s.zip](https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases/download/r36s-2026-12-23/wild-guns-reloaded-r36s.zip)** · [Releases](https://github.com/Riosporteador124/wild-guns-reloaded-r36s/releases) · [SHA-256](SHA256SUMS.txt)

**Probado por Dani en dArkOSRE, dArkOSClone, dArkOSEN y ArkOSClone.**

Adquiere [Wild Guns Reloaded en Steam](https://store.steampowered.com/app/585910/Wild_Guns_Reloaded/). Necesitas tu propia copia original. El ZIP del adaptador no incluye el juego.

**Versión requerida** · Windows x86 · Unity 5.5.0f3 Mono

> **Antes de empezar** · Guarda los originales en tu PC. Tras verificar la instalación, la consola elimina los archivos usados de gamedata. Conserva wildgunsreload/game/data/ para proteger tus partidas.

## Instalación

1. Extrae wild-guns-reloaded-r36s.zip en ports/ de la microSD. Deja Wild Guns Reloaded.sh junto a wildgunsreload/.
2. En ports/wildgunsreload/gamedata/ coloca los datos de tu copia original. Copia una sola carpeta WildGunsReloaded_Data o un ZIP, RAR o 7Z que la contenga.
3. Reserva 1,2 GB adicionales. Conecta la consola a Internet para obtener los módulos oficiales de Unity durante el primer inicio.
4. Abre Ports → Wild Guns Reloaded y espera a que termine la preparación. Si la cancelas, abre el port de nuevo para continuar.

### Preparación sin conexión

Coloca en `gamedata/` el módulo oficial de Unity de esta versión antes de abrir el port.

- `UnitySetup-Android-Support-for-Editor-5.5.0f3.exe`

## Controles

- Cruceta o stick izquierdo para navegar y moverte en ocho direcciones.
- R3 muestra u oculta los FPS.
- Select + Start cancela la preparación o sale del juego.

## Cómo se adaptó

El adaptador prepara los recursos de Unity para Linux ARM64 con cargador ARMv7, SDL2 y OpenGL ES 3. La imagen ocupa todo el panel y conserva el encuadre. El modo local guarda partidas y clasificaciones en game/data.

## Rendimiento

En las pruebas de la revisión v4 previas al ajuste de pantalla completa, Carson City 1-1 registró 55,2 FPS y el primer jefe 56,8 FPS.

## Si no arranca

Revisa la versión de PC, el espacio disponible y los nombres de archivo en `wildgunsreload/VERSION REQUERIDA.txt`. Para reinstalar, vuelve a copiar los originales desde el PC.

# Argos Home

Pantalla de inicio minimalista para Fire TV Stick, con tus fotos como polaroids, la hora, el tiempo y lo que suena. Incluye una app de Windows para instalarla y optimizar el Fire Stick.

| Parte | Carpeta | Estado |
|---|---|---|
| App de Windows (conexión, optimización, instalar ARGOS TV y el launcher) | `windows/` | Conexión, Limpieza, Velocidad, Privacidad, copias, ARGOS TV, launcher y Rendimiento |
| Launcher para el Fire Stick (Kotlin, Compose) | `android/` | Inicio, favoritas, todas las apps, lo que suena, el tiempo, fotos como polaroids y salvapantallas |
| Página del móvil para configurar el launcher | `android/app/src/main/assets/phone/` | Fotos, favoritas, ajustes y ciudad del tiempo |

## App de Windows

C# (.NET 10) con la interfaz en React, dentro de una ventana WebView2. Habla con el Fire Stick usando `adb` por Wi-Fi.

```
windows/
├── ArgosHome.slnx
├── src/ArgosHome.Core/        adb, lectura del dispositivo, búsqueda en red, ajustes (sin dependencias de UI)
├── src/ArgosHome.Windows/     ventana WinForms + WebView2 y servidor local (HttpListener en 127.0.0.1) con la API
├── tests/ArgosHome.Core.Tests/
├── web/                       interfaz React + Vite + TypeScript
└── publish.ps1                genera dist/Argos Home.exe (un solo archivo)
```

### Requisitos

- Windows 10/11 con WebView2 (viene con Windows 11).
- `adb.exe` (Android SDK Platform-Tools). La app lo busca, por este orden, en la variable `ARGOSHOME_ADB`, en una carpeta `platform-tools` junto al .exe, en el `PATH`, en `ANDROID_HOME`/`ANDROID_SDK_ROOT` y en la carpeta del SDK de Android Studio.
- Para compilar: .NET SDK 10 y Node.js 20 o superior.

### Compilar y ejecutar

```powershell
cd windows
dotnet build ArgosHome.slnx                    # la primera vez compila también la web (npm ci + build)
dotnet test tests/ArgosHome.Core.Tests
dotnet run --project src/ArgosHome.Windows
```

### Desarrollo de la interfaz con recarga en caliente

```powershell
# Terminal 1
cd windows/web; npm run dev
# Terminal 2
$env:ARGOSHOME_DEV_URL = "http://localhost:5173"
dotnet run --project windows/src/ArgosHome.Windows -p:SkipWebBuild=true
```

En este modo la API escucha en el puerto fijo 5180, el token es `dev` y las herramientas de desarrollo de WebView2 están activadas.

### Publicar

```powershell
cd windows; .\publish.ps1     # → windows/dist/Argos Home.exe (~50 MB, no necesita .NET instalado)
```

Compila antes el launcher de Android y lo mete dentro del exe. Necesita `android/key.properties` (la clave de firma); sin ella no publica.

### Seguridad de la API local

- Solo escucha en `127.0.0.1`, en un puerto aleatorio.
- Cada arranque genera un token que solo conoce la ventana de la app; las llamadas a `/api` sin él, o con otro `Host`, se rechazan con 403.
- Los enlaces a otras webs se abren en el navegador, nunca dentro de la app.

### API

| Método | Ruta | Qué hace |
|---|---|---|
| GET | `/api/status` | Si hay adb, la última IP usada y si hay un Fire Stick conectado |
| POST | `/api/scan` | Busca en la red local aparatos con el puerto 5555 (ADB por Wi-Fi) abierto |
| POST | `/api/connect` | `{ "host": "192.168.1.47" }` → `connected`, `waitingForApproval`, `unreachable`, `invalidAddress`, `adbMissing` o `failed` |
| POST | `/api/connect/check` | Vuelve a comprobar mientras se espera a que aceptes el aviso en la tele |
| POST | `/api/disconnect` | Desconecta |
| GET | `/api/device` | Modelo, Fire OS, RAM, almacenamiento y si ARGOS TV está instalada (y su versión) |
| GET | `/api/cleanup` | Catálogo de Limpieza con el estado real de cada app, la RAM que usa ahora y si una actualización la ha reactivado |
| POST | `/api/cleanup/apply` | `{ "selected": ["photos", …] }` → `202 { jobId }`. Guarda una copia y deja el Fire Stick como lo marcado |
| GET | `/api/backups` | Copias de seguridad del Fire Stick conectado, la más reciente primero |
| POST | `/api/backups/{id}/restore` | `202 { jobId }`. Guarda el estado actual y vuelve al de esa copia |
| GET | `/api/jobs/{id}?from=n` | Progreso y líneas nuevas del registro de un cambio en marcha (la consola del popup) |
| POST | `/api/quick/close-apps` · `/api/quick/clear-caches` | `202 { jobId }`. Cierra las apps en segundo plano (`am kill-all`) o vacía cachés (`pm trim-caches`); no dejan nada cambiado, así que no hacen copia |
| GET | `/api/argostv` | Versión de ARGOS TV instalada y la última publicada (GitHub `argos-tv-releases`) |
| POST | `/api/argostv/install` | `202 { jobId }`. Descarga e instala ARGOS TV; nunca toca una versión igual o más nueva |
| GET | `/api/benchmarks` · POST `/api/benchmarks/run` | Mediciones guardadas / medir ahora (`{ "label": "Antes" }`) |
| GET | `/api/launcher` | Versión del launcher que trae la app y la instalada, si el botón Inicio lo abre y si tiene el permiso de «Lo que suena» |
| POST | `/api/launcher/install` | `202 { jobId }`. Instala o actualiza el launcher (nunca baja de versión), da el permiso de «Lo que suena», lo compila (`cmd package compile`) para que vaya fluido desde el primer uso y, la primera vez, activa el botón Inicio |
| POST | `/api/launcher/home-button` | `{ "enabled": true }`. Activa o quita el servicio del botón Inicio sin tocar otros servicios de accesibilidad |

`/api/cleanup/apply` acepta también `"tuning": { "animations": "0.5", "limitAdTracking": true, "noUsageData": true, "quietNotifications": false }` (Velocidad y Privacidad). Los ajustes que toca están en `TuningCatalog` y entran en la misma copia de seguridad.

Al terminar de aplicar o deshacer espera 12 s: Android guarda el estado de las apps en disco unos segundos después, y un reinicio inmediato lo pierde (comprobado en un Fire TV Stick 4K Max).

Las apps se **desactivan** (`pm disable-user --user 0`), nunca se borran, y solo las del catálogo (`CleanupCatalog`); lo de «Se mantienen» nunca se toca. Las copias se guardan en `%APPDATA%\ArgosHome\devices\{serial}\backups\`, por número de serie del Fire Stick, así que siguen valiendo aunque cambie su IP.

## Launcher (Android)

Kotlin con Jetpack Compose, para Fire OS 6 o superior (Android 7.1+). Paquete `app.argos.home`.

```
android/
├── app/src/main/java/app/argos/home/
│   ├── MainActivity.kt            inicio, reposo y salvapantallas
│   ├── ui/                        reloj, dock, todas las apps, ajustes, «Lo que suena»
│   ├── backgrounds/               los 8 fondos dibujados (Canvas) y el pase con fundido
│   ├── data/                      apps instaladas y ajustes guardados
│   ├── media/                     sesión multimedia activa (NotificationListenerService)
│   └── home/                      servicio de accesibilidad del botón Inicio
└── app/build.gradle.kts           versión (launcherVersionCode / launcherVersionName) y firma
```

```powershell
cd android
.\gradlew.bat :app:assembleDebug        # APK de prueba
.\gradlew.bat :app:exportToWindows      # APK firmado → windows/src/ArgosHome.Windows/launcher/
```

- **Firma:** la clave es `android/secrets/argos-home-release.jks`, y `android/key.properties` dice dónde está y sus contraseñas (plantilla en `key.properties.example`). Ninguno de los dos va al repositorio. **Haz copia de esa clave:** sin ella no se puede actualizar el launcher instalado.
- **Versión:** sube `launcherVersionCode` en cada versión; la app de Windows nunca instala una versión menor encima de una mayor.
- **Botón Inicio:** Fire OS no deja cambiar la pantalla de inicio. Un servicio de accesibilidad detecta cuándo se abre el inicio de Amazon y abre Argos Home encima (se ve un instante el de Amazon). Solo recibe ese cambio de ventana.
- **Salvapantallas:** Fire OS solo acepta el modo Ambiente de Amazon como salvapantallas del sistema. Argos Home tiene el suyo: mientras está abierto mantiene la pantalla encendida, muestra el salvapantallas a los minutos elegidos y, pasado el tiempo de reposo de Fire OS, deja que el Fire Stick se duerma.
- **«Lo que suena»:** Android solo da las sesiones multimedia a un `NotificationListenerService` con permiso; la app de Windows lo concede con `cmd notification allow_listener`.
- **El tiempo:** Open-Meteo cada 30 minutos. En modo automático, la ciudad se saca una sola vez de la IP de casa con ipapi.co y se guarda; desde el móvil se puede elegir otra (buscador de Open-Meteo).
- **Fotos y página del móvil:** en la tele, *Ajustes → Configurar desde el móvil* abre un servidor HTTP mínimo (`phone/MiniHttpServer.kt`, puerto 8080) que solo funciona mientras esa pantalla está abierta. El móvil entra con el PIN de 4 cifras que muestra la tele (cinco fallos cambian el PIN) y recibe una cookie de sesión. El propio móvil reduce las fotos a 1920 px, lee su fecha EXIF y quita el resto de metadatos (ubicación incluida) antes de enviarlas. La página está en `assets/phone/index.html`, sin recursos externos.
- **Polaroids:** salen al azar, sin repetir ninguna hasta que han salido todas, y cada vez en un sitio distinto. La fecha usa la letra Patrick Hand (licencia OFL, en `assets/licenses/`). Como máximo 4 a la vez, sobre la misma foto desenfocada. Fire OS 8 es Android 11 y Compose solo desenfoca desde Android 12, así que el desenfoque se hace por software (box blur sobre una copia de 160 px).

## Rendimiento medido

Fire TV Stick 4K Max (2.ª gen., Fire OS 8.1.8.6), con el botón «Rendimiento» de la app de Windows: reinicio, 150 s de reposo, 20 s más tras pulsar Inicio y mediana de 5 muestras; apertura en frío, mediana de 3.

| | Estado original | Solo limpieza y ajustes | Limpieza, ajustes y Argos Home |
|---|---|---|---|
| CPU en reposo | 14,6 % | 12,5 % | **7,7 %** |
| RAM de los servicios de Amazon | 767 MB | 740 MB | **647 MB** |
| RAM libre | 630 MB | 611 MB | 595 MB |
| Procesos | 306 | 304 | 301 |
| Abrir ARGOS TV / Netflix / Prime Video | 0,59 / 0,72 / 0,68 s | 0,61 / 0,75 / 0,66 s | 0,58 / 0,73 / 0,65 s |

- Desactivar apps casi no cambia la CPU ni la RAM en reposo: esas apps rara vez estaban en marcha. Lo que aporta es privacidad (telemetría, reconocimiento de contenido, anuncios) y que nada se reproduzca solo.
- Lo que más baja la CPU en reposo es que el inicio de Amazon (avances que se reproducen solos, filas que se recargan) deje de estar en pantalla.
- La RAM libre no sube: Argos Home ocupa unos 95 MB y el inicio de Amazon sigue cargado debajo, porque Fire OS no deja quitarlo.
- El tiempo de apertura de las apps no cambia: depende de cada app, no del sistema.

La medición incluye también los **fotogramas lentos al navegar**: abre «Todas las apps» del launcher (extra `open_all_apps`), la recorre siempre igual con las flechas y lee `dumpsys gfxinfo`. La tabla de arriba es anterior a esa medida. El launcher no se cierra a la fuerza para medir su apertura, porque Android desactivaría el servicio del botón Inicio.

Navegación por «Todas las apps», 0.3.1 frente a la versión optimizada, en el mismo Fire Stick y sin fotos personales (29-12-2026, `input keyevent` con las dos instaladas a la vez):

| | 0.3.1 recién instalada | 0.3.1 compilada entera | Optimizada (se compila al instalar) |
|---|---|---|---|
| Fotogramas lentos | 96 % | 45 % | **0,7 %** |
| 90 % de los fotogramas en | 40 ms | 35 ms | **8 ms** |
| Arranque en frío | 432 ms | 394 ms | **376 ms** |

### Reglas para que siga siendo ligero

- Lo que se repite con el tiempo va en `WhileVisible` (`ui/Clock.kt`), no en `LaunchedEffect`: este sigue en marcha detrás de otra app.
- Nada de animaciones continuas a la velocidad de la pantalla: mantienen la tele redibujando 60 veces por segundo.
- Los paneles llevan `trapFocus()` (`ui/Focus.kt`), para que las flechas no lleguen a los botones que tapan.
- Varias lecturas del Fire Stick seguidas van juntas con `AdbClient.ShellAllAsync`.

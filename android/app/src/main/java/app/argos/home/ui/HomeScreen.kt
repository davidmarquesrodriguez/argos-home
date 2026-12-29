package app.argos.home.ui

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.provider.Settings
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.em
import app.argos.home.BuildConfig
import app.argos.home.HomeRequest
import app.argos.home.backgrounds.BackgroundSlideshow
import app.argos.home.data.AppEntry
import app.argos.home.data.AppsRepository
import app.argos.home.data.LauncherPrefs
import app.argos.home.data.NowPlayingLook
import app.argos.home.data.PhotoStore
import app.argos.home.data.PhotoStyle
import app.argos.home.data.SamsungTv
import app.argos.home.data.TvResult
import app.argos.home.data.VpnMonitor
import app.argos.home.data.Weather
import app.argos.home.data.WeatherRepository
import app.argos.home.data.SaverAfter
import app.argos.home.data.SlideEvery
import app.argos.home.media.NowPlayingCenter
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch

private enum class Overlay { None, AllApps, Settings, Pairing }

@Composable
fun HomeScreen(homePressed: Flow<HomeRequest>, saverOn: StateFlow<Boolean>) {
    val context = LocalContext.current
    val prefs = remember { LauncherPrefs.get(context) }
    val apps by remember { AppsRepository.get(context) }.apps.collectAsState()
    val storedFavorites by prefs.favorites.collectAsState()
    val look by prefs.nowPlayingLook.collectAsState()
    val every by prefs.slideEvery.collectAsState()
    val saverAfter by prefs.saverAfter.collectAsState()
    val saver by saverOn.collectAsState()
    val photos by remember { PhotoStore.get(context) }.photos.collectAsState()
    val photoStyle by prefs.photoStyle.collectAsState()
    val showDate by prefs.showDate.collectAsState()
    val weatherOn by prefs.weatherOn.collectAsState()
    val place by prefs.place.collectAsState()
    val weather by remember { WeatherRepository.get(context) }.weather.collectAsState()
    val vpnMonitor = remember { VpnMonitor.get(context) }
    val vpn by vpnMonitor.state.collectAsState()
    val vpnApp by prefs.vpnApp.collectAsState()
    val samsung = remember { SamsungTv.get(context) }
    val scope = rememberCoroutineScope()
    var fireTvHdmi by remember { mutableStateOf(prefs.fireTvHdmi) }
    var askingTv by remember { mutableStateOf(false) }
    // In the screensaver the clock, dock and widget fade out but stay in place, so focus is kept.
    val uiAlpha by animateFloatAsState(if (saver) 0f else 1f, tween(800), label = "ui")

    var overlay by remember { mutableStateOf(Overlay.None) }
    var editing by remember { mutableStateOf<String?>(null) }
    // Only written here: ToastHost is the one that reads it, so a message does not recompose the home screen.
    val toastState = remember { mutableStateOf<String?>(null) }
    var toast by toastState

    // Remembered, so the dock and the drawer are only composed again when the apps really change.
    val installed = remember(apps) { apps.orEmpty().associateBy { it.packageName } }
    val favorites = remember(installed, storedFavorites) {
        (storedFavorites ?: LauncherPrefs.DEFAULT_FAVORITES).filter { it in installed }.take(LauncherPrefs.MAX_FAVORITES)
    }
    val dockApps = remember(installed, favorites) { favorites.mapNotNull(installed::get) }
    // These panels cover the whole screen: what is behind them is not worth drawing.
    val covered = overlay == Overlay.AllApps || overlay == Overlay.Pairing

    val firstDock = remember { FocusRequester() }
    val allAppsButton = remember { FocusRequester() }
    val gear = remember { FocusRequester() }
    var returnFocusTo by remember { mutableStateOf<FocusRequester?>(null) }

    fun close() {
        if (overlay == Overlay.Pairing) {
            // Back from the QR screen returns to the settings it was opened from.
            overlay = Overlay.Settings
            return
        }
        returnFocusTo = if (overlay == Overlay.Settings) gear else allAppsButton
        overlay = Overlay.None
    }

    // Home on the remote (or the Amazon home being replaced) always lands on a clean home screen.
    LaunchedEffect(homePressed) {
        homePressed.collect { request ->
            fireTvHdmi = prefs.fireTvHdmi
            overlay = if (request == HomeRequest.AllApps) Overlay.AllApps else Overlay.None
            editing = null
            returnFocusTo = if (request == HomeRequest.AllApps) null else firstDock
        }
    }
    LaunchedEffect(apps != null) { if (apps != null) firstDock.requestWhenReady() }
    LaunchedEffect(returnFocusTo, overlay) {
        val target = returnFocusTo ?: return@LaunchedEffect
        if (overlay == Overlay.None) {
            target.requestWhenReady()
            returnFocusTo = null
        }
    }
    LaunchedEffect(saver) {
        if (saver) {
            overlay = Overlay.None
            editing = null
        }
    }

    // A launcher never closes with Back.
    BackHandler(enabled = true) {
        when {
            editing != null -> editing = null
            overlay != Overlay.None -> close()
        }
    }

    val launch: (AppEntry) -> Unit = remember(context) {
        { app ->
            try {
                context.startActivity(app.launchIntent())
            } catch (e: ActivityNotFoundException) {
                toastState.value = "No se puede abrir ${app.label}"
            } catch (e: SecurityException) {
                toastState.value = "No se puede abrir ${app.label}"
            }
        }
    }

    fun openVpnApp() {
        val pkg = vpnMonitor.appToOpen(vpnApp)
        val app = pkg?.let(installed::get)
        when {
            app != null -> launch(app)
            pkg != null -> {
                val intent = context.packageManager.getLeanbackLaunchIntentForPackage(pkg) ?: context.packageManager.getLaunchIntentForPackage(pkg)
                if (intent != null) openSafely(context, intent) { toast = it } else toast = "No se puede abrir la app de la VPN"
            }
            else -> toast = "No encuentro la app de la VPN"
        }
    }

    fun changeInput(input: app.argos.home.data.TvInput) {
        scope.launch {
            val result = samsung.send(input) { askingTv = true }
            askingTv = false
            toast = when (result) {
                TvResult.Sent -> null
                TvResult.NotFound -> "No encuentro la tele Samsung. ¿Está en la misma red?"
                TvResult.Denied -> "La tele no ha dado permiso. Prueba otra vez y pulsa «Permitir»."
                is TvResult.Failed -> "No se ha podido cambiar la entrada"
            }
        }
    }

    ScreenUnits {
        val unit = u
        Box(Modifier.fillMaxSize().background(Color.Black)) {
            // Personal photos when there are any; otherwise the drawn landscapes.
            if (photos.isNotEmpty()) {
                PhotoBackdrop(photos, photoStyle, every.seconds, showDate, saver, covered)
            } else {
                BackgroundSlideshow(every.seconds)
            }
            // Darker at the top and bottom so the clock and the dock read on any picture.
            Box(
                Modifier.fillMaxSize().graphicsLayer { alpha = if (covered) 0f else uiAlpha }.background(
                    Brush.verticalGradient(
                        0f to Color(0x73000000), 0.3f to Color.Transparent, 0.5f to Color.Transparent, 1f to Color(0x99000000),
                    ),
                ),
            )

            Column(
                Modifier
                    .fillMaxSize()
                    .graphicsLayer { alpha = if (covered) 0f else uiAlpha }
                    .padding(start = unit * 4.4f, end = unit * 4.4f, top = unit * 3.6f, bottom = unit * 3.4f),
            ) {
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.Top) {
                    ClockBlock(weather.takeIf { weatherOn })
                    Spacer(Modifier.weight(1f))
                    // Any VPN on: a shield, well apart from the settings icon so it is not read as the weather's place.
                    vpn?.let { state ->
                        VpnShield(state, onOpen = ::openVpnApp)
                        Spacer(Modifier.width(unit * 2f))
                    }
                    GearButton(Modifier.focusRequester(gear)) { overlay = Overlay.Settings }
                }
                Spacer(Modifier.weight(1f))
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.Bottom) {
                    Dock(
                        favorites = dockApps,
                        editing = editing,
                        firstFocus = firstDock,
                        allAppsFocus = allAppsButton,
                        onOpen = launch,
                        onAllApps = { overlay = Overlay.AllApps },
                        onStartEdit = { editing = it },
                        onMove = { pkg, delta ->
                            val list = favorites.toMutableList()
                            val i = list.indexOf(pkg)
                            val j = i + delta
                            if (i >= 0 && j in list.indices) {
                                list[i] = list[j].also { list[j] = list[i] }
                                prefs.setFavorites(list)
                            }
                        },
                        onRemove = { pkg ->
                            prefs.setFavorites(favorites - pkg)
                            editing = null
                            returnFocusTo = firstDock
                            toast = "${installed[pkg]?.label ?: "App"} quitada de favoritas"
                        },
                        onEndEdit = { editing = null },
                    )
                    Spacer(Modifier.weight(1f))
                    if (look != NowPlayingLook.Hidden) NowPlayingSlot(look, visible = !saver && !covered)
                }
            }

            // TV inputs: three dots on the left, between the clock and the dock.
            if (overlay == Overlay.None) {
                InputsRail(
                    fireTvHdmi = fireTvHdmi,
                    onChoose = ::changeInput,
                    modifier = Modifier.align(Alignment.CenterStart).padding(start = unit * 1.5f).graphicsLayer { alpha = uiAlpha },
                )
            }

            if (editing != null) EditHint(Modifier.align(Alignment.TopCenter).padding(top = unit * 3.8f))

            if (overlay == Overlay.AllApps) {
                AllAppsDrawer(
                    apps = apps.orEmpty(),
                    favorites = favorites,
                    onOpen = launch,
                    onToggleFavorite = { app ->
                        if (app.packageName in favorites) {
                            prefs.setFavorites(favorites - app.packageName)
                            toast = "${app.label} quitada de favoritas"
                        } else if (favorites.size >= LauncherPrefs.MAX_FAVORITES) {
                            toast = "Máximo ${LauncherPrefs.MAX_FAVORITES} favoritas"
                        } else {
                            prefs.setFavorites(favorites + app.packageName)
                            toast = "${app.label} añadida a favoritas"
                        }
                    },
                )
            }
            if (overlay == Overlay.Settings) {
                SettingsSheet(
                    look = look,
                    every = every,
                    saverAfter = saverAfter,
                    hasPhotos = photos.isNotEmpty(),
                    photoStyle = photoStyle,
                    showDate = showDate,
                    weatherLabel = if (!weatherOn) "Oculto" else place?.name ?: "Automático",
                    onLook = prefs::setNowPlayingLook,
                    onEvery = prefs::setSlideEvery,
                    onSaverAfter = prefs::setSaverAfter,
                    onPhotoStyle = prefs::setPhotoStyle,
                    onShowDate = prefs::setShowDate,
                    onWeather = { prefs.setWeatherOn(!weatherOn) },
                    onPhone = { overlay = Overlay.Pairing },
                    onFireTvSettings = { openSafely(context, Intent(Settings.ACTION_SETTINGS)) { toast = it } },
                    onAmazonHome = {
                        // Lets the Amazon home stay open this once; the next Home press comes back here.
                        prefs.amazonHomeAllowedUntil = System.currentTimeMillis() + 5_000
                        openSafely(context, Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME).setPackage(AMAZON_HOME)) { toast = it }
                    },
                    modifier = Modifier.align(Alignment.CenterEnd),
                )
            }

            if (overlay == Overlay.Pairing) PairingScreen(onClose = ::close)
            if (askingTv) TvPermissionCard(Modifier.align(Alignment.Center))

            AnimatedVisibility(
                saver,
                enter = fadeIn(tween(800)),
                exit = fadeOut(tween(400)),
                modifier = Modifier.align(Alignment.BottomEnd).padding(end = unit * 4f, bottom = unit * 3.4f),
            ) { SaverClock(weather.takeIf { weatherOn }) }

            ToastHost(toastState, Modifier.align(Alignment.BottomCenter).padding(bottom = unit * 12f))
        }
    }
}

/** Reads what is playing on its own: a change of song does not touch the rest of the home screen. */
@Composable
private fun NowPlayingSlot(look: NowPlayingLook, visible: Boolean) {
    val nowPlaying by NowPlayingCenter.state.collectAsState()
    nowPlaying?.let { NowPlayingWidget(it, look, visible) }
}

/** A short message that goes away by itself. */
@Composable
private fun ToastHost(toast: MutableState<String?>, modifier: Modifier) {
    val text = toast.value
    // Kept while it fades out, when the message is already gone.
    var last by remember { mutableStateOf("") }
    LaunchedEffect(text) {
        if (text != null) {
            last = text
            delay(1800)
            toast.value = null
        }
    }
    AnimatedVisibility(text != null, enter = fadeIn(), exit = fadeOut(), modifier = modifier) { Pill(text ?: last) }
}

const val AMAZON_HOME = "com.amazon.tv.launcher"

private fun openSafely(context: Context, intent: Intent, onError: (String) -> Unit) {
    try {
        context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    } catch (e: ActivityNotFoundException) {
        onError("No está disponible en este aparato")
    }
}

@Composable
private fun ClockBlock(weather: Weather?) {
    val now by rememberNow()
    val unit = u
    val shadow = Shadow(Color(0x4D000000), blurRadius = 20f)
    Column {
        BasicText(
            formatTime(now),
            style = TextStyle(
                color = Palette.Ink,
                fontSize = uSp(6.4f),
                fontWeight = FontWeight.ExtraLight,
                fontFamily = Sans,
                letterSpacing = (-0.03).em,
                lineHeight = uSp(6.4f * 0.9f),
                shadow = shadow,
            ),
        )
        Spacer(Modifier.height(unit * 0.9f))
        BasicText(
            formatDate(now),
            style = TextStyle(color = Palette.Ink.copy(alpha = 0.8f), fontSize = uSp(1.25f), fontFamily = Sans, letterSpacing = 0.02.em, shadow = shadow),
        )
        // The weather: one small line under the date.
        if (weather != null) {
            Spacer(Modifier.height(unit * 0.7f))
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(unit * 0.6f), modifier = Modifier.alpha(0.8f)) {
                WeatherIcon(weather.sky, Palette.Ink, Modifier.size(unit * 1.5f))
                val style = TextStyle(color = Palette.Ink, fontSize = uSp(1.25f), fontFamily = Sans, letterSpacing = 0.02.em, shadow = shadow)
                BasicText("${weather.temperature}°", style = style)
                BasicText(weather.text, style = style)
            }
        }
    }
}

/** Screensaver corner: a small clock (and the temperature) and, below it, what is playing. */
@Composable
private fun SaverClock(weather: Weather?) {
    val nowPlaying by NowPlayingCenter.state.collectAsState()
    val now by rememberNow()
    val unit = u
    val shadow = Shadow(Color(0x99000000), blurRadius = 16f)
    Column(horizontalAlignment = Alignment.End) {
        BasicText(
            formatTime(now) + (weather?.let { " · ${it.temperature}°" } ?: ""),
            style = TextStyle(color = Palette.Ink, fontSize = uSp(3.6f), fontWeight = FontWeight.ExtraLight, fontFamily = Sans, shadow = shadow),
        )
        nowPlaying?.let { np ->
            Spacer(Modifier.height(unit * 0.6f))
            BasicText(
                "♪ " + listOfNotNull(np.title, np.artist).joinToString(" · "),
                maxLines = 1,
                style = TextStyle(color = Palette.Ink.copy(alpha = 0.85f), fontSize = uSp(1.1f), fontFamily = Sans, shadow = shadow),
            )
        }
    }
}

@Composable
private fun GearButton(modifier: Modifier, onClick: () -> Unit) {
    var focused by remember { mutableStateOf(false) }
    val unit = u
    Box(
        contentAlignment = Alignment.Center,
        modifier = modifier
            .size(unit * 3.2f)
            .graphicsLayer { val s = if (focused) 1.1f else 1f; scaleX = s; scaleY = s; alpha = if (focused) 1f else 0.75f }
            .clip(CircleShape)
            .background(if (focused) Palette.GlassHi else Color.Transparent)
            .onFocusChanged { focused = it.isFocused }
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onClick),
    ) { SlidersIcon(if (focused) Palette.OnGlassHi else Palette.Ink, Modifier.size(unit * 1.7f)) }
}

@Composable
private fun Dock(
    favorites: List<AppEntry>,
    editing: String?,
    firstFocus: FocusRequester,
    allAppsFocus: FocusRequester,
    onOpen: (AppEntry) -> Unit,
    onAllApps: () -> Unit,
    onStartEdit: (String) -> Unit,
    onMove: (String, Int) -> Unit,
    onRemove: (String) -> Unit,
    onEndEdit: () -> Unit,
) {
    val unit = u
    Row(horizontalArrangement = Arrangement.spacedBy(unit * 1.5f), verticalAlignment = Alignment.Bottom) {
        favorites.forEachIndexed { index, app ->
            // Keyed by package, so a moved app keeps its focus.
            key(app.packageName) {
                val isEditing = editing == app.packageName
                AppTile(
                    label = app.label,
                    labelMode = LabelMode.OnFocus,
                    editing = isEditing,
                    onClick = { if (!isEditing) onOpen(app) },
                    tileModifier = Modifier
                        .then(if (index == 0) Modifier.focusRequester(firstFocus) else Modifier)
                        .onPreviewKeyEvent { e ->
                            if (e.type != KeyEventType.KeyDown) return@onPreviewKeyEvent isEditing
                            when {
                                // ☰ Menú: ◀ ▶ move it, ▼ remove it, OK finish.
                                !isEditing && e.key == Key.Menu -> { onStartEdit(app.packageName); true }
                                !isEditing -> false
                                e.key == Key.DirectionLeft -> { onMove(app.packageName, -1); true }
                                e.key == Key.DirectionRight -> { onMove(app.packageName, +1); true }
                                e.key == Key.DirectionDown -> { onRemove(app.packageName); true }
                                e.key == Key.DirectionCenter || e.key == Key.Enter || e.key == Key.Back || e.key == Key.Menu -> { onEndEdit(); true }
                                else -> true
                            }
                        },
                ) { AppIcon(app, it) }
            }
        }
        AppTile(
            label = "Todas las apps",
            labelMode = LabelMode.OnFocus,
            onClick = onAllApps,
            tileModifier = Modifier
                .focusRequester(allAppsFocus)
                .then(if (favorites.isEmpty()) Modifier.focusRequester(firstFocus) else Modifier),
        ) { AllAppsIcon(it) }
    }
}

@Composable
private fun AllAppsDrawer(
    apps: List<AppEntry>,
    favorites: List<String>,
    onOpen: (AppEntry) -> Unit,
    onToggleFavorite: (AppEntry) -> Unit,
) {
    val unit = u
    val first = remember { FocusRequester() }
    LaunchedEffect(apps.isNotEmpty()) { if (apps.isNotEmpty()) first.requestWhenReady() }
    Column(
        Modifier
            .trapFocus()
            .fillMaxSize()
            .background(Palette.Scrim)
            .padding(horizontal = unit * 6f, vertical = unit * 4.4f),
    ) {
        Row(verticalAlignment = Alignment.Bottom) {
            BasicText("Todas las apps", style = TextStyle(color = Palette.Ink, fontSize = uSp(2.4f), fontWeight = FontWeight.Light, fontFamily = Sans))
            Spacer(Modifier.weight(1f))
            BasicText(
                "☰ Menú añade o quita de favoritas",
                style = TextStyle(color = Palette.Ink.copy(alpha = 0.55f), fontSize = uSp(1.05f), fontFamily = Sans),
            )
        }
        Spacer(Modifier.height(unit * 3f))
        LazyVerticalGrid(
            columns = GridCells.Fixed(8),
            // Room for the focused tile, which grows and rises.
            contentPadding = PaddingValues(top = unit * 1.4f, bottom = unit * 2f),
            horizontalArrangement = Arrangement.spacedBy(unit * 2.2f),
            verticalArrangement = Arrangement.spacedBy(unit * 2.4f),
            modifier = Modifier.fillMaxSize(),
        ) {
            itemsIndexed(apps, key = { _, app -> app.packageName }) { index, app ->
                Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.TopCenter) {
                    AppTile(
                        label = app.label,
                        labelMode = LabelMode.Always,
                        favorite = app.packageName in favorites,
                        onClick = { onOpen(app) },
                        tileModifier = Modifier
                            .then(if (index == 0) Modifier.focusRequester(first) else Modifier)
                            .onPreviewKeyEvent { e ->
                                if (e.type == KeyEventType.KeyDown && e.key == Key.Menu) {
                                    onToggleFavorite(app)
                                    true
                                } else {
                                    false
                                }
                            },
                    ) { AppIcon(app, it) }
                }
            }
        }
    }
}

@Composable
private fun SettingsSheet(
    look: NowPlayingLook,
    every: SlideEvery,
    saverAfter: SaverAfter,
    hasPhotos: Boolean,
    photoStyle: PhotoStyle,
    showDate: Boolean,
    weatherLabel: String,
    onLook: (NowPlayingLook) -> Unit,
    onEvery: (SlideEvery) -> Unit,
    onSaverAfter: (SaverAfter) -> Unit,
    onPhotoStyle: (PhotoStyle) -> Unit,
    onShowDate: (Boolean) -> Unit,
    onWeather: () -> Unit,
    onPhone: () -> Unit,
    onFireTvSettings: () -> Unit,
    onAmazonHome: () -> Unit,
    modifier: Modifier,
) {
    val unit = u
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { first.requestWhenReady() }
    Column(
        modifier
            .trapFocus()
            .fillMaxHeight()
            .width(unit * 32f)
            .background(Palette.Panel)
            .padding(horizontal = unit * 2.8f, vertical = unit * 4f),
        verticalArrangement = Arrangement.spacedBy(unit * 0.6f),
    ) {
        BasicText("Ajustes", style = TextStyle(color = Palette.Ink, fontSize = uSp(2.2f), fontWeight = FontWeight.Light, fontFamily = Sans))
        Spacer(Modifier.height(unit * 1.4f))
        Option("Configurar desde el móvil", "QR", Modifier.focusRequester(first), onClick = onPhone)
        // Photo options only mean something once there are personal photos.
        if (hasPhotos) {
            Option("Estilo de las fotos", photoStyle.label) {
                onPhotoStyle(PhotoStyle.entries[(photoStyle.ordinal + 1) % PhotoStyle.entries.size])
            }
            Option("Fecha en las fotos", if (showDate) "Sí" else "No") { onShowDate(!showDate) }
        }
        Option(if (hasPhotos) "Cambiar foto cada" else "Cambiar fondo cada", every.label) {
            onEvery(SlideEvery.entries[(every.ordinal + 1) % SlideEvery.entries.size])
        }
        Option("Salvapantallas", saverAfter.label) {
            onSaverAfter(SaverAfter.entries[(saverAfter.ordinal + 1) % SaverAfter.entries.size])
        }
        Option("Lo que suena", look.label) {
            onLook(NowPlayingLook.entries[(look.ordinal + 1) % NowPlayingLook.entries.size])
        }
        Option("El tiempo", weatherLabel, onClick = onWeather)
        Option("Inicio de Amazon", "›", onClick = onAmazonHome)
        Option("Ajustes de Fire TV", "›", onClick = onFireTvSettings)
        Spacer(Modifier.weight(1f))
        BasicText(
            "Las fotos, las favoritas y la ciudad del tiempo se cambian desde el móvil. Argos Home ${BuildConfig.VERSION_NAME}.",
            style = TextStyle(color = Palette.Ink.copy(alpha = 0.55f), fontSize = uSp(1.05f), fontFamily = Sans, lineHeight = uSp(1.6f)),
        )
    }
}

@Composable
private fun Option(title: String, value: String, modifier: Modifier = Modifier, onClick: () -> Unit) {
    var focused by remember { mutableStateOf(false) }
    val unit = u
    val ink = if (focused) Palette.OnGlassHi else Palette.Ink
    Row(
        verticalAlignment = Alignment.CenterVertically,
        modifier = modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(unit * 1f))
            .background(if (focused) Palette.GlassHi else Color.Transparent)
            .onFocusChanged { focused = it.isFocused }
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onClick)
            .padding(horizontal = unit * 1.3f, vertical = unit * 1.1f),
    ) {
        BasicText(title, style = TextStyle(color = ink, fontSize = uSp(1.3f), fontFamily = Sans))
        Spacer(Modifier.weight(1f))
        BasicText(value, style = TextStyle(color = ink.copy(alpha = if (focused) 0.7f else 0.55f), fontSize = uSp(1.15f), fontFamily = Sans))
    }
}

@Composable
private fun EditHint(modifier: Modifier) {
    Pill("◀ ▶ mover    ▼ quitar    OK listo", modifier)
}

@Composable
private fun Pill(text: String, modifier: Modifier = Modifier) {
    val unit = u
    BasicText(
        text,
        style = TextStyle(color = Palette.Ink, fontSize = uSp(1.2f), fontFamily = Sans, textAlign = TextAlign.Center),
        modifier = modifier
            .clip(RoundedCornerShape(50))
            .background(Color(0x99000000))
            .padding(horizontal = unit * 2.2f, vertical = unit * 0.9f),
    )
}


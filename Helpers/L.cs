using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickyWindows.Helpers;

/// <summary>
/// Spanish/English UI text. "Auto" follows the language you last spoke to Clicky,
/// falling back to the Windows display language.
/// </summary>
public static partial class L
{
    /// <summary>"Auto", "es" or "en" — set from settings at startup and when saved.</summary>
    public static string Setting { get; set; } = "Auto";

    private static volatile string? _lastSpoken; // "es" / "en" from the last transcript

    public static bool Es => Setting switch
    {
        "es" => true,
        "en" => false,
        _ => (_lastSpoken ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "es",
    };

    /// <summary>Records the language of what the user just said (for "Auto").</summary>
    public static void NoteSpoken(string text) => _lastSpoken = LooksSpanish(text) ? "es" : "en";

    // Accents/ñ/¿¡ or common Spanish function words outnumbering common English ones
    [GeneratedRegex(@"[áéíóúñ¿¡]", RegexOptions.IgnoreCase)]
    private static partial Regex SpanishChars();
    [GeneratedRegex(@"\b(el|la|los|las|de|del|que|es|en|un|una|por|para|con|como|qué|cómo|dónde|esto|este|esta|y|no|se|mi|tu)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SpanishWords();
    [GeneratedRegex(@"\b(the|a|an|of|to|is|in|it|and|what|how|where|this|that|you|my|your|on|for|with)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EnglishWords();

    public static bool LooksSpanish(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Es;
        int es = SpanishWords().Count(text) + 2 * SpanishChars().Count(text);
        int en = EnglishWords().Count(text);
        return es > en;
    }

    private static string T(string es, string en) => Es ? es : en;

    /// <summary>For prompts: the language replies should use.</summary>
    public static string CurrentLanguageName => Es ? "Spanish" : "English";

    // ── Computer use ────────────────────────────────────────────────────────
    public static string AgentDone => T("Listo.", "Done.");
    public static string AgentStopped => T("Me detuve.", "Stopped.");
    public static string AgentFailed => T("No pude terminar la tarea.", "I couldn't finish the task.");
    public static string AgentRefused => T("No puedo hacer eso.", "I can't do that one.");
    public static string AgentLimit => T("Llegué al límite de pasos y me detuve.", "I hit the step limit and stopped.");
    public static string AgentCostLimit => T("Llegué al límite de costo de la tarea y me detuve.", "I hit the cost limit for this task and stopped.");
    public static string AgentNotNow => T("De acuerdo, no lo hago.", "Okay, I won't.");
    public static string AgentCardTitle => T("¿Permitir que Clicky haga esto?", "Allow Clicky to do this?");
    public static string AgentAllowOnce => T("Permitir una vez", "Allow once");
    public static string AgentAlwaysAllow => T("Permitir siempre", "Always allow");
    public static string AgentNotNowButton => T("Cancelar", "Cancel");
    public static string AgentAskTitle => T("Clicky necesita tu confirmación", "Clicky needs your OK");
    public static string AgentYes => T("Sí, hazlo", "Yes, do it");
    public static string AgentNo => T("No", "No");
    public static string AgentStarting(int s) => T($"Empiezo en {s}… Esc para cancelar", $"Starting in {s}… Esc to cancel");
    public static string AgentWorkingHint => T("Mueve el ratón o pulsa Esc para detener", "Move your mouse or press Esc to stop");
    public static string AgentStep(string action) => action switch
    {
        "screenshot" or "zoom" => T("Mirando la pantalla…", "Looking at the screen…"),
        "type" => T("Escribiendo…", "Typing…"),
        "key" or "hold_key" => T("Pulsando teclas…", "Pressing keys…"),
        "scroll" => T("Desplazando…", "Scrolling…"),
        "wait" => T("Esperando…", "Waiting…"),
        "left_click_drag" => T("Arrastrando…", "Dragging…"),
        "mouse_move" or "cursor_position" => T("Moviendo el ratón…", "Moving the mouse…"),
        _ => T("Haciendo clic…", "Clicking…"),
    };
    // ── Engineer (Claude Code CLI) ──────────────────────────────────────────
    public static string EngineerNoCli => T("No encuentro Claude Code instalado en este equipo.", "I can't find Claude Code installed on this PC.");
    public static string EngineerLogin => T("Claude Code necesita que vuelvas a iniciar sesión: abre una terminal, escribe claude y luego /login.", "Claude Code needs you to sign in again: open a terminal, type claude, then /login.");
    public static string EngineerStarting(string folder) => T($"Le paso esto a Claude Code, en {folder}.", $"Handing this to Claude Code, in {folder}.");
    public static string EngineerWorkingHint => T("Claude Code está trabajando · di \"para\" para detener", "Claude Code is working · say \"stop\" to stop");
    public static string EngineerEditing(string file) => T($"Ahora edito {file}.", $"Editing {file} now.");
    public static string EngineerBuilding => T("Compilando.", "Building.");
    public static string EngineerStep(string tool, string file, string cmd) => tool switch
    {
        "Read" => T($"Leyendo {file}…", $"Reading {file}…"),
        "Edit" or "Write" => T($"Editando {file}…", $"Editing {file}…"),
        "Glob" or "Grep" => T("Buscando en el código…", "Searching the code…"),
        "Bash" => $"> {(cmd.Length > 80 ? cmd[..80] + "…" : cmd)}",
        _ => $"{tool}…",
    };
    public static (string Title, string Desc) AgentAlwaysAllowLabel => (T("Permitir siempre las tareas", "Always allow tasks"), T("Clicky empieza las tareas sin preguntar antes.", "Clicky starts tasks without asking first."));
    public static string SessionTitle => T("Clicky te escucha: di qué hacer", "Clicky is listening: say what to do");
    public static string SessionHint => T("Di \"para\" para detener una tarea · \"terminar sesión\" o Esc para salir", "Say \"stop\" to stop a task · \"end session\" or Esc to finish");
    public static string SessionStarted => T("Te escucho.", "I'm listening.");
    public static string SessionEnded => T("Sesión terminada.", "Session ended.");
    public static (string Title, string Desc) SessionDuckingLabel => (T("Bajar el volumen", "Lower media volume"), T("Baja la música y los videos durante el modo manos libres.", "Turns music and videos down during hands-free mode."));
    public static (string Title, string Desc) AgentQuietLabel => (T("Hablar menos", "Talk less"), T("Al hacer tareas solo dice \"Listo\", respuestas y problemas.", "While doing tasks it only says \"Done\", answers and problems."));
    public static string AgentModelLabel => T("Modelo para hacer tareas", "Model for doing tasks");
    public static string AgentCostLabel => T("Costo máximo por tarea (USD)", "Max cost per task (USD)");

    // ── Overlay feedback ────────────────────────────────────────────────────
    public static string NoMic => T("No oigo tu micrófono", "I can't hear your microphone");
    public static string NoConnect => T("No pude conectarme", "I couldn't connect");
    public static string AsrBusy => T("El dictado está ocupado, espera un segundo y prueba otra vez",
        "Speech-to-text is busy, wait a second and try again");
    public static string NotHeard => T("No te escuché bien", "Sorry, I didn't catch that");
    public static string NoAnswer => T("No pude responder", "Sorry, I couldn't answer");
    public static string Refused => T("No puedo ayudar con eso", "I can't help with that");
    public static string NeedKeys => T("Falta configurar tus claves API", "Add your API keys in Settings");
    public static string HandsFree => T("Manos libres: toca el atajo para terminar", "Hands-free: tap the shortcut to finish");
    public static string CopiedPaste => T("Copiado: pulsa Ctrl+V para pegar", "Copied: press Ctrl+V to paste");
    public static string LearnedWord(string word) => T($"Aprendí «{word}»", $"Learned \"{word}\"");
    public static string TeachWatch => T("Mira: ", "Watch: ");
    public static string TeachYourTurn => T("Tu turno. Te estoy mirando.", "Your turn. I'm watching.");
    public static string TeachGood => T("¡Eso es!", "Nice, that's it!");
    public static string TeachCap => T("Esta lección llegó a su límite de costo. La paro aquí.", "This lesson reached its cost limit, so I'll stop here.");
    public static string TeachEnded => T("Lección terminada.", "Lesson over.");
    public static string TeachFailed => T("No pude seguir con la lección.", "I couldn't continue the lesson.");
    public static string TutorWatching => T("Te sigo guiando…", "I'll keep guiding you…");
    public static string NoWriteText => T("No supe qué escribir", "I couldn't work out what to write");
    public static string[] Utterances => Es
        ? ["¡aquí!", "¡este!", "¡por aquí!", "¡clic aquí!", "¡aquí está!", "¡lo encontré!"]
        : ["right here!", "this one!", "over here!", "click this!", "here it is!", "found it!"];

    // ── Tray ────────────────────────────────────────────────────────────────
    public static string Ready(string hotkey) => T($"¡Clicky listo! Mantén {hotkey} para hablar.", $"Clicky ready! Hold {hotkey} to talk.");
    public static string HoldToTalk(string hotkey) => T($"Mantén {hotkey} para hablar", $"Hold {hotkey} to talk");
    public static string Mode(Services.ShortcutAction action) => action switch
    {
        Services.ShortcutAction.Dictate => T("Dictar", "Dictate"),
        Services.ShortcutAction.Write => T("Reescribir", "Rewrite"),
        Services.ShortcutAction.Prompt => T("Crear prompt", "Make prompt"),
        _ => T("Preguntar", "Ask")
    };
    public static string Processing(Services.ShortcutAction action) => action switch
    {
        Services.ShortcutAction.Write => T("Revisando texto…", "Cleaning up text…"),
        Services.ShortcutAction.Prompt => T("Creando prompt…", "Writing prompt…"),
        Services.ShortcutAction.Dictate => T("Transcribiendo…", "Transcribing…"),
        _ => PanelThinking
    };
    public static string ReleaseAsk => T("Suelta para preguntar", "Release to ask");
    public static string ReleaseInsert => T("Suelta para insertar en el cursor", "Release to insert at the cursor");
    public static string HoldMode => T("Mantén pulsado para hablar", "Hold to speak");
    public static string History => T("Historial", "History");
    public static string More => T("Más", "More");
    public static string AskAgain => T("Volver a preguntar", "Ask again");
    public static string YouAsked => T("Preguntaste", "You asked");
    public static string EngineerWarning => T("Claude Code podrá editar archivos y ejecutar comandos.",
        "Claude Code can edit files and run commands.");
    public static string RepeatUnavailable => T("Espera a que termine la tarea o sesión.", "Wait for the task or session to end.");
    public static string AgentWarning => T("Clicky podrá controlar el ratón y el teclado. Pulsa Esc para detenerlo.",
        "Clicky can control your mouse and keyboard. Press Esc to stop.");
    public static string PanelReady => T("Listo", "Ready");
    public static string PanelListening => T("Escuchando…", "Listening…");
    public static string PanelThinking => T("Pensando…", "Thinking…");
    public static string PanelSpeaking => T("Hablando…", "Speaking…");
    public static string PanelLastAnswer => T("Última respuesta", "Last answer");
    public static string PanelNoAnswer => T("Aún no hay respuestas. Mantén el atajo y pregunta algo.", "No answers yet. Hold the shortcut and ask something.");
    public static string PanelDictations => T("Dictados recientes (clic para copiar)", "Recent dictations (click to copy)");
    public static string PanelCopy => T("Copiar", "Copy");
    public static string PanelCopied => T("Copiado ✓", "Copied ✓");
    public static string PanelShortcuts(string dictate, string write, string prompt) => T(
        $"Dictar: {dictate}  ·  Reescribir: {write}  ·  Crear prompt: {prompt}",
        $"Dictate: {dictate}  ·  Rewrite: {write}  ·  Make prompt: {prompt}");
    public static string MenuSettings => T("Configuración…", "Settings…");
    public static string MenuLog => T("Ver registro", "View log");
    public static string MenuFolder => T("Abrir carpeta de datos", "Open data folder");
    public static string MenuPause => T("Pausar Clicky", "Pause Clicky");
    public static string Paused => T("en pausa (atajos desactivados)", "paused (shortcuts off)");
    public static string MenuQuit => T("Salir de Clicky", "Quit Clicky");
    public static string AlreadyRunning => T("Clicky ya está abierto. Búscalo en la bandeja del sistema.", "Clicky is already running. Check the system tray.");

    // ── Setup window ────────────────────────────────────────────────────────
    public static string SetupTitle => T("Clicky — Configuración", "Clicky — Setup");
    public static string SetupIntro => T(
        "Tus claves se guardan cifradas con tu cuenta de Windows.",
        "Your keys are stored encrypted with your Windows account.");
    public static string KeyClaude => T("Clave API de Claude (Anthropic)", "Claude (Anthropic) API key");
    public static string KeyAssembly => T("Clave API de AssemblyAI (voz a texto)", "AssemblyAI API key (speech-to-text)");
    public static string KeyEleven => T("Clave API de ElevenLabs (opcional)", "ElevenLabs API key (optional)");
    public static string Saved => T("guardada", "saved");
    public static string NotSet => T("sin configurar", "not set");
    public static string Test => T("Probar", "Test");
    public static string Testing => T("Probando…", "Testing…");
    public static string TestOk => T("✓ funciona", "✓ works");
    public static string TestFail(string why) => T($"✗ {why}", $"✗ {why}");
    public static string VoiceLabel => T("Voz", "Voice");
    public static string VoiceAuto => T("Automática (ElevenLabs si hay clave, si no Windows)", "Automatic (ElevenLabs if a key is set, else Windows)");
    public static string VoiceEleven => "ElevenLabs";
    public static string VoiceWindows => T("Windows (gratis, sin conexión)", "Windows (free, offline)");
    public static string VoiceNameLabel => T("Voz elegida", "Voice name");
    public static string VoiceByLanguage => T("Automática según el idioma", "Automatic by language");
    public static string Preview => T("Escuchar", "Preview");
    public static string LoadingVoices => T("Cargando voces…", "Loading voices…");
    public static string VoicesFailed(string why) => T($"No se pudieron cargar las voces: {why}", $"Could not load voices: {why}");
    public static string ElevenFreeNote => T(
        "Plan gratis: solo voces predefinidas o tuyas por API.",
        "Free plan: only premade or your own voices work through the API.");
    public static string PreviewText => T("Hola, soy Clicky. Así sueno.", "Hi, I'm Clicky. This is how I sound.");
    public static string MicLabel => T("Micrófono", "Microphone");
    public static string MicDefault => T("Predeterminado de Windows", "Windows default");
    public static string MicDevices => T("DISPOSITIVOS", "DEVICES");
    public static string MicLevelGroup => T("NIVEL", "LEVEL");
    public static string MicHint => T("Habla: la barra debe moverse.", "Speak: the bar should move.");
    public static string TabKeys => T("Claves", "Keys");
    public static string TabVoice => T("Voz", "Voice");
    public static string TabShortcuts => T("Atajos", "Shortcuts");
    public static string TabDictation => T("Dictado", "Dictation");
    public static string TabGeneral => T("General", "General");
    public static string TabAgent => T("Agente", "Agent");
    public static (string Title, string Desc) HotkeyAsk => (T("Preguntar a Clicky", "Ask Clicky"), T("Habla sobre lo que hay en tu pantalla.", "Talk about what is on your screen."));
    public static (string Title, string Desc) HotkeyDictate => (T("Dictar", "Dictate"), T("Escribe lo que dices donde está el cursor.", "Types what you say at the text cursor."));
    public static (string Title, string Desc) HotkeyWrite => (T("Escribir", "Write"), T("Redacta texto usando la pantalla como contexto.", "Writes text using the screen as context."));
    public static (string Title, string Desc) HotkeyPrompt => (T("Prompt para IA", "AI prompt"), T("Ordena tus ideas en un prompt conciso.", "Turns your thoughts into a concise prompt."));
    public static string HotkeyHelp => T(
        "Mantén el atajo y habla; suelta para terminar. Dictar, Escribir y Prompt: doble toque = manos libres (toca otra vez para terminar). Esc cancela. Se aceptan solo modificadores, p. ej. Ctrl+Win.",
        "Hold the shortcut and talk; release to finish. Dictate, Write and Prompt: double-tap = hands-free (tap again to finish). Esc cancels. Modifier-only shortcuts like Ctrl+Win work.");
    public static string HotkeyChange => T("Cambiar", "Change");
    public static string HotkeyPress => T("Pulsa la combinación… (Esc cancela)", "Press the combination… (Esc cancels)");
    public static string HotkeyInvalid => T("Usa Ctrl, Alt o Win con otra tecla, o dos modificadores (Ctrl+Win).", "Use Ctrl, Alt or Win with another key, or two modifiers (Ctrl+Win).");
    public static string HotkeyDuplicate(string combo) => T($"{combo} ya está asignado a otra acción.", $"{combo} is already assigned to another action.");
    public static string HotkeyResetAll => T("Restablecer atajos", "Reset to defaults");
    public static string HotkeyOff => T("Desactivar", "Turn off");
    public static string Off => T("Desactivado", "Off");
    public static (string Title, string Desc) CleanupLabel => (T("Limpieza con IA", "AI cleanup"), T("Arregla la puntuación y quita muletillas y autocorrecciones.", "Fixes punctuation and removes fillers and self-corrections."));
    public static (string Title, string Desc) LearnLabel => (T("Aprender correcciones", "Learn corrections"), T("Aprende las palabras que corriges justo después de dictar.", "Learns words you fix right after dictating."));
    public static (string Title, string Desc) RecordLabel => (T("Guardar grabaciones", "Keep recordings"), T("Solo en este PC, para el informe de precisión.", "On this PC only, for the accuracy report."));
    public static string ReportButton => T("Informe de precisión", "Accuracy report");
    public static string ReportNone => T("Aún no hay grabaciones: activa la casilla, guarda y dicta.", "No recordings yet: tick the box, save and dictate.");
    public static string ReportProgress(string step) => T($"Transcribiendo de nuevo {step}…", $"Re-transcribing {step}…");
    public static string ReportFailed(string error) => T($"Falló el informe: {error}", $"Report failed: {error}");
    public static string DictionaryLabel => T("DICCIONARIO PERSONAL", "PERSONAL DICTIONARY");
    public static string AddWord => T("Añadir", "Add");
    public static string AddWordPlaceholder => T("Añade una palabra o nombre", "Add a word or name");
    public static string DictionaryHint => T("Se usan para reconocer y escribir bien nombres, marcas y términos.", "Used to recognize and spell names, brands and terms correctly.");
    public static string VoiceSpeedLabel => T("Velocidad de la voz", "Voice speed");
    public static (string Title, string Desc) CopyAnswersLabel => (T("Copiar respuestas", "Copy answers"), T("Copia cada respuesta al portapapeles.", "Puts each answer on the clipboard."));
    public static (string Title, string Desc) TutorOption => (T("Modo tutor", "Tutor mode"), T("Sigue mirando la pantalla y te guía paso a paso.", "Keeps watching the screen and guides you step by step."));
    public static string GroupOptions => T("OPCIONES", "OPTIONS");
    public static string GroupWork => T("TRABAJO", "WORK");
    public static string SubGeneral => T("Modelos, idioma y cómo se comporta Clicky.", "Models, language and how Clicky behaves.");
    public static string SubKeys => T("Las claves se guardan cifradas solo en este PC.", "Keys are stored encrypted on this PC only.");
    public static string SubVoice => T("Cómo te responde Clicky en voz alta.", "How Clicky talks back to you.");
    public static string SubMic => T("Qué micrófono escucha Clicky.", "Which microphone Clicky listens to.");
    public static string SubDictation => T("Cómo se escribe lo que dictas.", "How your dictation gets typed.");
    public static string SubShortcuts => T("Mantén pulsada una combinación para usar cada acción.", "Hold a combination to use each action.");
    public static string SubAgent => T("Clicky puede usar tu ordenador por ti.", "Clicky can use your computer for you.");
    public static string TutorLabel => T("Modo tutor: seguir mirando la pantalla y guiarte paso a paso", "Tutor mode: keep watching the screen and guide you step by step");
    public static (string Title, string Desc) AutostartLabel => (T("Iniciar con Windows", "Start with Windows"), T("Clicky se abre al iniciar sesión.", "Clicky opens when you sign in."));
    public static string SpeakerLabel => T("Altavoz", "Speaker");
    public static string TestSound => T("Probar sonido", "Test sound");
    public static string SpeakerHint => T("La voz de ElevenLabs usa este altavoz; la voz de Windows usa el predeterminado.", "The ElevenLabs voice uses this speaker; the Windows voice uses the default one.");
    public static (string Title, string Desc) CaptionsLabel => (T("Subtítulos", "Captions"), T("Muestra lo que dice Clicky junto al cursor.", "Shows what Clicky says next to the cursor."));
    public static string TabCursor => T("Cursor", "Cursor");
    public static string SubCursor => T("Cómo se ve el cursor de Clicky y cuándo aparece.", "How Clicky's cursor looks and when it shows.");
    public static string CursorColorGroup => T("COLOR", "COLOR");
    public static string CursorShowGroup => T("MOSTRAR EL CURSOR", "SHOW THE CURSOR");
    public static string CursorAlways => T("Siempre", "Always");
    public static string CursorActive => T("Mientras está activo", "While active");
    public static string CursorPointing => T("Solo al señalar", "Only when pointing");
    public static string ColorBlue => T("Azul", "Blue");
    public static string ColorPurple => T("Morado", "Purple");
    public static string ColorPink => T("Rosa", "Pink");
    public static string ColorOrange => T("Naranja", "Orange");
    public static (string Title, string Desc) ScreenHighlightLabel => (T("Resaltar la pantalla", "Screen highlight"), T("Borde brillante alrededor de la pantalla mientras Clicky escucha y piensa.", "Glowing edge around the screen while Clicky listens and thinks."));
    public static (string Title, string Desc) ShowInRecordingsLabel => (T("Mostrar en grabaciones de pantalla", "Show in screen recordings"), T("El cursor, la barra y las tarjetas salen en grabaciones y capturas, también en las que ve Claude.", "Cursor, bar and cards show in recordings and screenshots, including the ones Claude sees."));
    public static (string Title, string Desc) ShowNotchLabel => (T("Barra de Clicky", "Clicky bar"), T("Barra negra arriba en el centro de la pantalla.", "Black bar at the top center of the screen."));
    public static string ModelLabel => T("Modelo diario", "Everyday model");
    public static string EscalationLabel => T("Preguntas difíciles", "Hard questions");
    public static string EscalationOff => T("Desactivado", "Off");
    public static string LanguageLabel => T("Idioma", "Language");
    public static string LanguageAuto => T("Automático", "Automatic");
    public static string Save => T("Guardar", "Save");
    public static string SaveDone => T("Guardado ✓", "Saved ✓");
    public static string Cancel => T("Cancelar", "Cancel");
    public static string SaveFailed(string why) => T($"No se pudo guardar: {why}", $"Could not save: {why}");
}

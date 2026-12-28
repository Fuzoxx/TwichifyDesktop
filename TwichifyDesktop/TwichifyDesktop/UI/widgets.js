// Pages Widgets : affiche les VRAIS widgets Twichify (Musique, Chat, Bandeau) dans l'application.
// Les liens (qui contiennent le jeton de l'utilisateur) viennent de C# via l'API Twichify ; ils ne sont gardés
// qu'en mémoire, vidés à la déconnexion, et ne sont copiés dans le presse-papiers que sur clic.

(function () {
    const host = window.chrome && window.chrome.webview;
    const WIDGETS = ["music", "chat", "banner"];

    let urls = null;
    let requesting = false;
    let current = null;

    // Aperçu en mode test (fausses données du widget, ?test=1) : jamais copié dans le lien OBS.
    const testMode = {};

    function parts(widget) {
        const section = document.getElementById(`page-${widget}`);

        return {
            frame: section.querySelector(".widget-frame"),
            stage: section.querySelector(".widget-stage"),
            note: section.querySelector(".widget-note")
        };
    }

    function setNote(widget, text) {
        const { stage, note } = parts(widget);
        stage.classList.remove("loaded");
        note.textContent = text;
    }

    function load(widget, force) {
        const { frame, stage } = parts(widget);
        const url = urls && urls[widget];

        if (!url || (frame.dataset.loaded === "1" && !force)) return;

        stage.classList.remove("loaded");
        frame.onload = () => stage.classList.add("loaded");
        frame.dataset.loaded = "1";
        const query = { music: ["preview=1"], chat: ["preview=1", "test=1"], banner: ["preview=1", "test=1"] }[widget].slice();
        if (testMode[widget] && !query.includes("test=1")) query.push("test=1");
        frame.src = query.length ? `${url}?${query.join("&")}` : url;
    }

    // Aperçus musique et chat : réglages en cours d'édition, envoyés au vrai widget.
    const liveSettings = {};

    function post(widget, message) {
        const { frame } = parts(widget);
        const url = urls && urls[widget];

        // Cible limitée à l'origine du site : sans effet tant que le widget n'est pas chargé.
        if (url && frame.contentWindow) frame.contentWindow.postMessage(message, new URL(url).origin);
    }

    function preview(settings, widget = "music") {
        liveSettings[widget] = settings;
        post(widget, { type: "twichify:settings", settings });
    }

    function play(action) {
        post("music", { type: action === "exit" ? "twichify:exit" : "twichify:entry" });
    }

    window.addEventListener("message", event => {
        if (!event.data || event.data.type !== "twichify:ready") return;

        const widget = WIDGETS.find(name => parts(name).frame.contentWindow === event.source);
        if (widget && liveSettings[widget]) preview(liveSettings[widget], widget);
    });

    document.querySelectorAll("[data-widget-play]").forEach(button => {
        button.addEventListener("click", () => play(button.dataset.widgetPlay));
    });

    function request() {
        if (requesting) return;

        if (!host) {
            WIDGETS.forEach(w => setNote(w, "Les widgets sont disponibles dans l'application Twichify Desktop."));
            return;
        }

        requesting = true;
        host.postMessage({ type: "widgets.get" });
    }

    function activate(page) {
        current = WIDGETS.includes(page) ? page : null;

        if (!current) return;

        if (urls) load(current, false);
        else request();

        // Réglages du widget musique : chargés la première fois que la page est ouverte.
        if (current === "music" && window.TwichifyMusicSettings) window.TwichifyMusicSettings.activate();
        if (current === "chat" && window.TwichifyChatSettings) window.TwichifyChatSettings.activate();
        if (current === "banner" && window.TwichifyBannerSettings) window.TwichifyBannerSettings.activate();
    }

    function reload(widget) {
        if (urls && WIDGETS.includes(widget)) load(widget, true);
    }

    function setTest(widget, on) {
        if (!WIDGETS.includes(widget)) return;

        testMode[widget] = Boolean(on);
        reload(widget);
    }

    function reset() {
        urls = null;
        Object.keys(liveSettings).forEach(key => delete liveSettings[key]);
        requesting = false;

        Object.keys(testMode).forEach(key => delete testMode[key]);
        if (window.TwichifyMusicSettings) window.TwichifyMusicSettings.reset();
        if (window.TwichifyChatSettings) window.TwichifyChatSettings.reset();
        if (window.TwichifyBannerSettings) window.TwichifyBannerSettings.reset();

        WIDGETS.forEach(widget => {
            const { frame } = parts(widget);
            frame.dataset.loaded = "";
            frame.removeAttribute("src");
            setNote(widget, "Chargement du widget…");
        });
    }

    // ---------- Boutons ----------

    document.querySelectorAll("[data-widget-reload]").forEach(button => {
        button.addEventListener("click", () => {
            if (!current) return;

            if (urls) load(current, true);
            else request();
        });
    });

    document.querySelectorAll("[data-widget-copy]").forEach(button => {
        const label = button.textContent;
        let timer = null;

        button.addEventListener("click", () => {
            if (host) host.postMessage({ type: "widgets.copy", widget: button.dataset.widgetCopy });
        });

        button.flash = text => {
            button.textContent = text;
            clearTimeout(timer);
            timer = setTimeout(() => (button.textContent = label), 1800);
        };
    });

    // ---------- Réponses de C# ----------

    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (!msg) return;

            if (msg.type === "widgets.sync" && msg.data) {
                const text = msg.data.ok
                    ? "Source audio autorisée envoyée à ton widget ✓"
                    : `Envoi vers Twichify impossible : ${msg.data.error}`;
                document.getElementById("music-sync").textContent = text;
                document.getElementById("home-sync").textContent = text;
            } else if (msg.type === "widgets" && msg.data && msg.data.urls) {
                requesting = false;
                urls = msg.data.urls;
                if (current) load(current, false);
            } else if (msg.type === "widgets.error") {
                requesting = false;
                WIDGETS.forEach(w => setNote(w, String(msg.data || "Widgets indisponibles.")));
            } else if (msg.type === "widgets.copied" && msg.data) {
                // Le même lien peut être copié depuis l'accueil et depuis la page du widget.
                document.querySelectorAll(`[data-widget-copy="${msg.data.widget}"]`).forEach(button => {
                    if (button.flash) button.flash(msg.data.ok ? "Lien copié ✓" : "Copie impossible");
                });
            }
        });
    }

    window.TwichifyWidgets = { activate, reset, reload, setTest, preview, play };
})();

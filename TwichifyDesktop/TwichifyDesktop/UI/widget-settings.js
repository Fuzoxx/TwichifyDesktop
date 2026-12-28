// Réglages du widget Musique, modifiables depuis Desktop.
// Mêmes réglages, mêmes valeurs par défaut, mêmes plages et mêmes presets que la page « Widget musique » du dashboard.
// Lecture : GET /api/desktop/widget-settings. Écriture : POST /api/user/design-setup (route existante du site),
// via C# avec le jeton de l'ordinateur : la configuration MongoDB est donc partagée avec le site.
// Aucune donnée n'est injectée via innerHTML : tout passe par textContent / propriétés DOM.

(function () {
    const host = window.chrome && window.chrome.webview;
    const mount = document.getElementById("music-settings");
    if (!mount) return;

    const TABS = [
        ["appearance", "Apparence"],
        ["elements", "Éléments"],
        ["animation", "Animation"],
        ["behavior", "Comportement"],
        ["sources", "Sources"]
    ];

    const LAYOUTS = [
        ["default", "Horizontal", "Slim, pochette à gauche"],
        ["minimal", "Vertical", "Compact, pochette au-dessus"]
    ];

    const ANIMATIONS = [
        ["expand", "Déploiement", "La carte monte et s'élargit"],
        ["reveal", "Pochette qui glisse", "La pochette ouvre la carte"],
        ["slide", "Glissement", "Entre depuis la gauche"],
        ["fade", "Fondu", "Apparition en douceur"],
        ["pop", "Zoom", "Léger effet de zoom"]
    ];

    const SPEEDS = [["slow", "Lente"], ["normal", "Normale"], ["fast", "Rapide"]];
    const SOURCE_OPTIONS = {
        desktop: ["Twichify Desktop", "Musique détectée sur tes ordinateurs autorisés."],
        spotify: ["Spotify", "Musique du compte Spotify relié."]
    };

    function normalizeSourcePriority(value) {
        const requested = Array.isArray(value) ? value : typeof value === "string" ? [value] : [];
        const order = [...new Set(requested.filter(source =>
            typeof source === "string" && Object.prototype.hasOwnProperty.call(SOURCE_OPTIONS, source)))];
        Object.keys(SOURCE_OPTIONS).forEach(source => {
            if (!order.includes(source)) order.push(source);
        });
        return order;
    }

    const ELEMENT_TOGGLES = [
        ["showCover", "Pochette"],
        ["showArtist", "Artiste"],
        ["showProgress", "Progression"],
        ["showTimestamp", "Horodatage"],
        ["showEqualizer", "Égaliseur"],
        ["isRotating", "Rotation CD"],
        ["enableGlow", "Effet néon"],
        ["enableBlurBg", "Flou fond"]
    ];

    const PRESETS = [
        { id: "classic", label: "Classique", desc: "Réglages par défaut", config: { layout: "default", fontFamily: "font-sans", accentColor: "#22c55e", borderRadius: "15", bgOpacity: "60", blurAmount: "10", enableGlow: true, enableBlurBg: true, glowPulse: false, animationStyle: "expand" } },
        { id: "neon", label: "Néon", desc: "Violet lumineux, pochette qui glisse", config: { layout: "default", fontFamily: "google:Orbitron", accentColor: "#a855f7", borderRadius: "18", bgOpacity: "55", blurAmount: "14", enableGlow: true, enableBlurBg: true, glowPulse: true, animationStyle: "reveal" } },
        { id: "minimal", label: "Minimal", desc: "Compact, sobre, fondu", config: { layout: "minimal", fontFamily: "google:Inter", accentColor: "#ffffff", borderRadius: "20", bgOpacity: "70", blurAmount: "12", enableGlow: false, enableBlurBg: true, glowPulse: false, animationStyle: "fade" } },
        { id: "retro", label: "Rétro", desc: "Mono ambre, angles nets", config: { layout: "default", fontFamily: "google:Space Mono", accentColor: "#f59e0b", borderRadius: "6", bgOpacity: "85", blurAmount: "10", enableGlow: false, enableBlurBg: false, glowPulse: false, animationStyle: "slide" } },
        { id: "glass", label: "Verre", desc: "Flou et transparence", config: { layout: "default", fontFamily: "google:Poppins", accentColor: "#38bdf8", borderRadius: "24", bgOpacity: "35", blurAmount: "24", enableGlow: true, enableBlurBg: true, glowPulse: false, animationStyle: "pop" } }
    ];

    const state = {
        status: "idle", // idle | loading | ready | error
        error: "",
        values: null,
        saved: "",
        pending: "",
        tab: "appearance",
        fontCategory: "all",
        fonts: [],
        categories: {},
        saving: false,
        message: null,
        testMode: false
    };

    // Références aux éléments à mettre à jour sans tout redessiner (curseurs, interrupteurs).
    let bar = null;

    // ---------- Données ----------

    // Même lecture que la page du dashboard : un champ absent reprend sa valeur par défaut.
    function normalize(s) {
        s = s || {};

        return {
            sourcePriority: normalizeSourcePriority(s.sourcePriority),
            layout: s.layout || "default",
            fontFamily: s.fontFamily || "font-sans",
            showCover: s.showCover !== false,
            showProgress: s.showProgress !== false,
            showTimestamp: s.showTimestamp !== false,
            showArtist: s.showArtist !== false,
            isRotating: !!s.isRotating,
            enableGlow: s.enableGlow !== false,
            enableBlurBg: s.enableBlurBg !== false,
            accentColor: s.accentColor || "#22c55e",
            borderRadius: String(s.borderRadius || "15"),
            bgOpacity: String(s.bgOpacity || "60"),
            blurAmount: String(s.blurAmount || "10"),
            showEqualizer: !!s.showEqualizer,
            autoHide: !!s.autoHide,
            autoHideSeconds: String(s.autoHideSeconds || 10),
            animationStyle: s.animationStyle || "expand",
            animationSpeed: s.animationSpeed || "normal",
            trackChangeAnimation: s.trackChangeAnimation !== false,
            glowPulse: !!s.glowPulse
        };
    }

    // Même corps que le site : les curseurs restent des chaînes, la durée de masquage est un nombre.
    function payload() {
        return { ...state.values, autoHideSeconds: Number(state.values.autoHideSeconds) || 10 };
    }

    function isDirty() {
        return state.values !== null && JSON.stringify(state.values) !== state.saved;
    }

    // ---------- Utilitaires DOM ----------

    function el(tag, className, ...children) {
        const node = document.createElement(tag);
        if (className) node.className = className;

        for (const child of children) {
            if (child === null || child === undefined || child === false) continue;
            node.append(child instanceof Node ? child : document.createTextNode(String(child)));
        }

        return node;
    }

    function button(className, label, onClick) {
        const node = el("button", className, label);
        node.type = "button";
        node.addEventListener("click", onClick);
        return node;
    }

    // ---------- Modifications ----------

    function edited() {
        if (state.message) {
            state.message = null;
            if (bar && bar.message) bar.message.remove();
        }

        updateBar();
    }

    function set(key, value, redraw) {
        state.values[key] = value;
        edited();
        if (redraw) render();

        // Rejoue l'entrée pour voir le nouveau style d'animation.
        if ((key === "animationStyle" || key === "animationSpeed") && window.TwichifyWidgets) window.TwichifyWidgets.play("entry");
    }

    function updateBar() {
        if (!bar) return;

        // Aperçu en direct : appelé à chaque modification et à chaque rendu.
        if (window.TwichifyWidgets) window.TwichifyWidgets.preview(payload());

        const dirty = isDirty();
        bar.dirty.classList.toggle("show", dirty);
        bar.save.disabled = !dirty || state.saving;
        bar.discard.disabled = !dirty || state.saving;
        bar.save.textContent = state.saving ? "Enregistrement…" : "Enregistrer";
    }

    function applyPreset(config) {
        Object.assign(state.values, config);
        edited();
        render();
        if (window.TwichifyWidgets) window.TwichifyWidgets.play("entry");
    }

    function discard() {
        if (!isDirty()) return;

        state.values = JSON.parse(state.saved);
        state.message = null;
        render();
    }

    function save() {
        if (!host || !isDirty() || state.saving) return;

        state.saving = true;
        state.message = null;
        state.pending = JSON.stringify(state.values);

        render();
        host.postMessage({ type: "widgets.settings.save", widget: "music", settings: payload() });
    }

    // ---------- Contrôles ----------

    function chips(options, current, onPick) {
        const box = el("div", "ws-chips");

        options.forEach(([value, label, title]) => {
            const chip = button(`ws-chip${value === current ? " active" : ""}`, label, () => onPick(value));
            if (title) chip.title = title;
            box.append(chip);
        });

        return box;
    }

    function cards(options, current, onPick) {
        const box = el("div", "ws-cards");

        options.forEach(([value, label, description]) => {
            box.append(button(`ws-card${value === current ? " active" : ""}`, "", () => onPick(value)));
            const card = box.lastChild;
            card.append(el("strong", "", label), el("small", "", description));
        });

        return box;
    }

    function slider(label, key, min, max, suffix) {
        const value = el("span", "", `${state.values[key]} ${suffix}`);

        const input = document.createElement("input");
        input.type = "range";
        input.min = String(min);
        input.max = String(max);
        input.value = state.values[key];
        input.setAttribute("aria-label", label);

        input.addEventListener("input", () => {
            state.values[key] = input.value;
            value.textContent = `${input.value} ${suffix}`;
            edited();
        });

        return el("div", "ws-slider", el("div", "ws-slider-top", label, value), input);
    }

    function toggle(label, key) {
        const input = document.createElement("input");
        input.type = "checkbox";
        input.checked = Boolean(state.values[key]);

        const row = el("label", `ws-toggle${input.checked ? " on" : ""}`, label, input);

        input.addEventListener("change", () => {
            state.values[key] = input.checked;
            row.classList.toggle("on", input.checked);
            edited();
        });

        return row;
    }

    function block(title, ...children) {
        return el("div", "ws-block", title ? el("h3", "ws-section", title) : null, ...children);
    }

    // ---------- Onglets ----------

    function appearanceTab() {
        const v = state.values;

        const presets = el("div", "ws-chips");

        PRESETS.forEach(preset => {
            const active = Object.entries(preset.config).every(([key, value]) => v[key] === value);
            const chip = button(`ws-chip${active ? " active" : ""}`, preset.label, () => applyPreset(preset.config));
            chip.title = preset.desc;
            presets.append(chip);
        });

        // Typographie : filtre par catégorie, puis liste des polices proposées par le site.
        const categoryKeys = ["all", ...new Set(state.fonts.map(f => f.category))];
        const categoryChips = chips(
            categoryKeys.map(key => [key, state.categories[key] || key]),
            state.fontCategory,
            key => {
                state.fontCategory = key;
                render();
            });

        const fontList = el("div", "ws-cards");
        fontList.style.maxHeight = "270px";
        fontList.style.overflowY = "auto";

        state.fonts
            .filter(f => state.fontCategory === "all" || f.category === state.fontCategory)
            .forEach(font => {
                const card = button(`ws-card${v.fontFamily === font.id ? " active" : ""}`, "", () => set("fontFamily", font.id, true));
                card.append(el("strong", "", font.label), el("small", "", state.categories[font.category] || font.category));
                fontList.append(card);
            });

        const color = document.createElement("input");
        color.type = "color";
        color.value = v.accentColor;
        color.setAttribute("aria-label", "Couleur d'accent");

        const hex = el("code", "", v.accentColor);

        color.addEventListener("input", () => {
            state.values.accentColor = color.value;
            hex.textContent = color.value;
            edited();
        });

        return [
            block("Presets rapides", presets),
            block("Structure", cards(LAYOUTS, v.layout, value => set("layout", value, true))),
            block("Typographie", categoryChips, fontList,
                el("p", "ws-state", `${state.fonts.length} polices. Les polices Google sont chargées par OBS à l'affichage du widget (connexion internet requise).`)),
            block("", el("div", "ws-field",
                el("div", "", el("strong", "", "Couleur d'accent"), el("small", "", "Barre de progression, néon, égaliseur")),
                el("div", "ws-color", hex, color))),
            block("",
                slider("Puissance du flou", "blurAmount", 0, 40, "px"),
                slider("Transparence fond", "bgOpacity", 0, 100, "%"),
                slider("Rayon de courbure", "borderRadius", 0, 40, "px"))
        ];
    }

    function elementsTab() {
        const grid = el("div", "ws-toggles");
        ELEMENT_TOGGLES.forEach(([key, label]) => grid.append(toggle(label, key)));

        return [block("Éléments affichés", grid)];
    }

    function animationTab() {
        const v = state.values;

        const toggles = el("div", "ws-toggles");
        toggles.append(toggle("Anim. changement", "trackChangeAnimation"), toggle("Néon pulsant", "glowPulse"));

        return [
            block("Style d'entrée et de sortie",
                cards(ANIMATIONS, v.animationStyle, value => set("animationStyle", value, true)),
                el("p", "ws-state", "La sortie reprend le style choisi, en sens inverse.")),
            block("Vitesse", chips(SPEEDS, v.animationSpeed, value => set("animationSpeed", value, true))),
            block("", toggles,
                el("p", "ws-state", "« Anim. changement » adoucit le titre et la pochette à chaque nouveau morceau. « Néon pulsant » demande l'effet néon."))
        ];
    }

    function behaviorTab() {
        const v = state.values;

        const autoHide = el("div", "ws-toggles");
        autoHide.append(toggle("Masquage auto", "autoHide"));

        // Le curseur de durée n'a de sens que si le masquage automatique est actif : on redessine au changement.
        const autoHideInput = autoHide.querySelector("input");
        autoHideInput.addEventListener("change", () => render());

        const testInput = document.createElement("input");
        testInput.type = "checkbox";
        testInput.checked = state.testMode;

        const testRow = el("label", `ws-toggle${state.testMode ? " on" : ""}`, "Aperçu en mode test", testInput);

        testInput.addEventListener("change", () => {
            state.testMode = testInput.checked;
            testRow.classList.toggle("on", state.testMode);
            if (window.TwichifyWidgets) window.TwichifyWidgets.setTest("music", state.testMode);
        });

        const testToggles = el("div", "ws-toggles");
        testToggles.append(testRow);

        return [
            block("Masquage automatique",
                autoHide,
                el("p", "ws-state", "Le widget ne s'affiche que quelques secondes à chaque nouveau morceau, puis se retire avec l'animation de sortie."),
                v.autoHide ? slider("Durée d'affichage par morceau", "autoHideSeconds", 1, 60, "s") : null),
            block("Tester sans être en live", testToggles,
                el("p", "ws-state", "L'aperçu joue de fausses données en boucle (titre très long, changements de morceau, pauses) avec les réglages affichés."))
        ];
    }

    function sourcesTab() {
        const v = state.values;
        const list = el("ol", "ws-source-list");
        const move = (source, targetIndex) => {
            const order = [...v.sourcePriority];
            const fromIndex = order.indexOf(source);
            if (fromIndex < 0 || targetIndex < 0 || targetIndex >= order.length || fromIndex === targetIndex) return;
            order.splice(fromIndex, 1);
            order.splice(targetIndex, 0, source);
            set("sourcePriority", order, true);
        };

        v.sourcePriority.forEach((source, index) => {
            const [label, description] = SOURCE_OPTIONS[source];
            const row = el("li", "ws-source-row");
            row.draggable = true;
            row.addEventListener("dragstart", event => {
                event.dataTransfer.effectAllowed = "move";
                event.dataTransfer.setData("text/plain", source);
                row.classList.add("dragging");
            });
            row.addEventListener("dragend", () => row.classList.remove("dragging"));
            row.addEventListener("dragover", event => event.preventDefault());
            row.addEventListener("drop", event => {
                event.preventDefault();
                const dragged = event.dataTransfer.getData("text/plain");
                move(dragged, index);
            });

            const number = el("span", "ws-source-number", index + 1);
            const info = el("span", "ws-source-info", el("strong", "", label), el("small", "", description));
            const actions = el("span", "ws-source-actions");
            const up = button("ws-source-move", "↑", () => move(source, index - 1));
            const down = button("ws-source-move", "↓", () => move(source, index + 1));
            up.setAttribute("aria-label", `Monter ${label} dans les priorités`);
            down.setAttribute("aria-label", `Descendre ${label} dans les priorités`);
            up.disabled = index === 0;
            down.disabled = index === v.sourcePriority.length - 1;
            actions.append(up, down);
            row.append(el("span", "ws-source-grip", "⋮⋮"), number, info, actions);
            list.append(row);
        });

        return [
            block("Priorité des sources",
                list,
                el("p", "ws-state", "La première source configurée disponible est prioritaire. Une source en pause masque le widget au lieu de basculer. L'ordre est partagé avec le dashboard."))
        ];
    }

    // ---------- Rendu ----------

    function render() {
        bar = null;

        // Boutons d'enregistrement : dans l'en-tête de la page, comme sur le site.
        const head = document.getElementById("music-head");
        head.replaceChildren();

        if (state.status === "idle") {
            mount.replaceChildren();
            return;
        }

        const panel = el("div", "ws");

        if (state.status === "loading") {
            panel.append(el("p", "ws-state", "Chargement des réglages du widget…"));
            mount.replaceChildren(panel);
            return;
        }

        if (state.status === "error") {
            panel.append(
                el("p", "ws-state", state.error || "Réglages indisponibles."),
                button("ghost-button ws-retry", "Réessayer", load));
            mount.replaceChildren(panel);
            return;
        }

        const dirty = el("span", "ws-dirty", el("i", ""), "Modifications non enregistrées");
        const discardButton = button("ghost-button", "Annuler", discard);
        const saveButton = button("primary-button", "Enregistrer", save);

        head.append(dirty, discardButton, saveButton);

        let messageNode = null;

        if (state.message) {
            messageNode = el("div", `ws-msg ${state.message.kind}`, state.message.text);
            panel.append(messageNode);
        }

        const tabs = el("div", "ws-tabs");

        TABS.forEach(([id, label]) => {
            tabs.append(button(`ws-tab${state.tab === id ? " active" : ""}`, label, () => {
                state.tab = id;
                render();
            }));
        });

        panel.append(tabs);

        const content = { appearance: appearanceTab, elements: elementsTab, animation: animationTab, behavior: behaviorTab, sources: sourcesTab }[state.tab]();
        panel.append(...content);

        mount.replaceChildren(panel);

        bar = { dirty, save: saveButton, discard: discardButton, message: messageNode };
        updateBar();
    }

    // ---------- Communication avec C# ----------

    function load() {
        if (!host) {
            state.status = "error";
            state.error = "Les réglages sont disponibles dans l'application Twichify Desktop.";
            render();
            return;
        }

        state.status = "loading";
        render();
        host.postMessage({ type: "widgets.settings.get" });
    }

    function activate() {
        if (state.status === "idle") load();
    }

    function reset() {
        state.status = "idle";
        state.values = null;
        state.saved = "";
        state.message = null;
        state.saving = false;
        state.testMode = false;
        state.tab = "appearance";
        render();
    }

    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (!msg) return;

            if (msg.type === "widgets.settings" && msg.data && state.status === "loading") {
                state.values = normalize(msg.data.music);
                state.saved = JSON.stringify(state.values);
                state.fonts = Array.isArray(msg.data.fonts) ? msg.data.fonts : [];
                state.categories = msg.data.categories || {};
                state.status = "ready";
                render();
            } else if (msg.type === "widgets.settings.error" && state.status === "loading") {
                state.status = "error";
                state.error = String(msg.data || "Réglages indisponibles.");
                render();
            } else if (msg.type === "widgets.settings.saved" && msg.data && msg.data.widget === "music") {
                state.saving = false;

                if (msg.data.ok) {
                    state.saved = state.pending;
                    state.message = { kind: "ok", text: "Réglages enregistrés : ils sont déjà appliqués à ton widget, aussi sur le site." };
                    if (window.TwichifyWidgets) window.TwichifyWidgets.reload("music");
                } else {
                    state.message = { kind: "error", text: String(msg.data.error || "L'enregistrement a échoué.") };
                }

                render();
            }
        });
    }

    window.TwichifyMusicSettings = { activate, reset };
})();

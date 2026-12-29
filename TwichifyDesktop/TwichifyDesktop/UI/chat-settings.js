// Réglages du widget Chat : mêmes champs, valeurs par défaut, plages et presets que le dashboard.
// Lecture : GET /api/desktop/widget-settings. Écriture : POST /api/user/chat-widget-setup, via C#.
// La détection des bots reste sur le site (elle demande une permission Twitch dans le navigateur).

(function () {
    const host = window.chrome && window.chrome.webview;
    const mount = document.getElementById("chat-settings");
    const head = document.getElementById("chat-head");
    if (!mount) return;

    const TABS = [["look", "Apparence"], ["behavior", "Comportement"], ["roles", "Rôles"], ["moderation", "Modération"], ["position", "Position"]];
    const THEMES = [["glass", "Glassmorphism"], ["dark", "Dark Clean"], ["neon", "Neon Cyber"], ["transparent", "Invisible"],
        ["compact", "Compact"], ["epure", "Épuré"], ["retro", "Rétro Synthwave"], ["aurora", "Aurora"]];
    const ANIMATIONS = [["slide", "Glissement"], ["fade", "Fondu"], ["bounce", "Rebond"], ["none", "Aucune"]];
    const POSITIONS = [["top-left", "Haut gauche"], ["top-right", "Haut droite"], ["bottom-left", "Bas gauche"], ["bottom-right", "Bas droite"]];
    const ROLES = [["broadcaster", "Streamer", "#ef4444"], ["moderator", "Modérateur", "#22c55e"], ["vip", "VIP", "#ec4899"],
        ["subscriber", "Abonné", "#a855f7"], ["bot", "Bot", "#f97316"]];
    const PRESETS = [
        ["Streamer Pro", { theme: "glass", animation: "slide", fontSize: "14", fontFamily: "google:Poppins" }],
        ["Minimaliste", { theme: "epure", animation: "fade", fontSize: "13", fontFamily: "google:Inter" }],
        ["Compact", { theme: "compact", animation: "none", fontSize: "12", fontFamily: "font-sans" }],
        ["Arcade Rétro", { theme: "retro", animation: "bounce", fontSize: "16", fontFamily: "google:VT323" }],
        ["Cyber Néon", { theme: "neon", animation: "slide", fontSize: "15", fontFamily: "google:Orbitron" }],
        ["Cosmic", { theme: "aurora", animation: "fade", fontSize: "14", fontFamily: "google:Montserrat" }]
    ];
    // Champs saisis en texte « a, b, c » et enregistrés en liste.
    const LISTS = ["moderationWords", "ignoredUsers", "hiddenBots"];

    let status = "idle";
    let values = null;
    let saved = "";
    let pending = "";
    let fonts = [];
    let tab = "look";
    let message = null;
    let saving = false;
    let actions = null;

    function normalize(c) {
        c = c || {};
        const roles = {};
        ROLES.forEach(([key, , color]) => {
            const role = (c.roleHighlights || {})[key] || {};
            roles[key] = { enabled: !!role.enabled, color: role.color || color };
        });

        const result = {
            theme: c.theme || "glass",
            fontFamily: c.fontFamily || "font-sans",
            fontSize: String(c.fontSize || "14"),
            showBadges: c.showBadges !== false,
            hideBots: !!c.hideBots,
            hideCommands: !!c.hideCommands,
            animation: c.animation || "slide",
            maxMessages: String(c.maxMessages || "8"),
            position: c.position || "bottom-left",
            widgetWidth: String(c.widgetWidth || "380"),
            showTimestamps: !!c.showTimestamps,
            showColors: c.showColors !== false,
            compactMode: !!c.compactMode,
            charLimit: String(c.charLimit ?? 0),
            messageLifetime: String(c.messageLifetime ?? 15),
            showReplies: !!c.showReplies,
            highlightFirstMessage: !!c.highlightFirstMessage,
            moderationMode: c.moderationMode === "censor" ? "censor" : "hide",
            roleHighlights: roles
        };
        LISTS.forEach(key => (result[key] = (c[key] || []).join(", ")));
        return result;
    }

    function payload() {
        const result = { ...values, charLimit: Number(values.charLimit) || 0, messageLifetime: Number(values.messageLifetime) || 0 };
        LISTS.forEach(key => {
            result[key] = values[key].split(",").map(item => item.trim().replace(/^@/, "")).filter(Boolean);
        });
        return result;
    }

    const isDirty = () => values !== null && JSON.stringify(values) !== saved;

    function el(tag, className, ...children) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        node.append(...children.filter(child => child !== null && child !== undefined && child !== false));
        return node;
    }

    function button(className, label, onClick) {
        const node = el("button", className, label);
        node.type = "button";
        node.addEventListener("click", onClick);
        return node;
    }

    function changed(redraw) {
        message = null;
        if (redraw) render();
        else update();
    }

    function update() {
        if (!actions) return;
        if (window.TwichifyWidgets) window.TwichifyWidgets.preview(payload(), "chat");

        const dirty = isDirty();
        actions.dirty.classList.toggle("show", dirty);
        actions.save.disabled = actions.discard.disabled = !dirty || saving;
        actions.save.textContent = saving ? "Enregistrement…" : "Enregistrer";
    }

    function chips(options, current, pick) {
        return el("div", "ws-chips", ...options.map(([value, label]) =>
            button(`ws-chip${value === current ? " active" : ""}`, label, () => pick(value))));
    }

    function choice(title, options, key) {
        return block(title, chips(options, values[key], value => {
            values[key] = value;
            changed(true);
        }));
    }

    function block(title, ...children) {
        return el("div", "ws-block", title ? el("h3", "ws-section", title) : null, ...children);
    }

    function toggle(label, object, key) {
        const input = document.createElement("input");
        input.type = "checkbox";
        input.checked = !!object[key];
        const row = el("label", `ws-toggle${input.checked ? " on" : ""}`, label, input);
        input.addEventListener("change", () => {
            object[key] = input.checked;
            row.classList.toggle("on", input.checked);
            changed(false);
        });
        return row;
    }

    function toggles(...pairs) {
        return el("div", "ws-toggles", ...pairs.map(([key, label]) => toggle(label, values, key)));
    }

    function slider(label, key, min, max, step, format) {
        const output = el("span", "", format(values[key]));
        const input = document.createElement("input");
        Object.assign(input, { type: "range", min, max, step, value: values[key] });
        input.setAttribute("aria-label", label);
        input.addEventListener("input", () => {
            values[key] = input.value;
            output.textContent = format(input.value);
            changed(false);
        });
        return el("div", "ws-slider", el("div", "ws-slider-top", label, output), input);
    }

    function textList(label, key) {
        const input = el("textarea", "ws-text");
        input.rows = 3;
        input.value = values[key];
        input.placeholder = "Sépare par des virgules";
        input.setAttribute("aria-label", label);
        input.addEventListener("input", () => {
            values[key] = input.value;
            changed(false);
        });
        return block(label, input);
    }

    const TAB_CONTENT = {
        look() {
            const presets = el("div", "ws-chips", ...PRESETS.map(([label, config]) => {
                const active = Object.entries(config).every(([key, value]) => values[key] === value);
                return button(`ws-chip${active ? " active" : ""}`, label, () => {
                    Object.assign(values, config);
                    changed(true);
                });
            }));

            const select = el("select", "ws-text", ...fonts.map(font => new Option(font.label, font.id)));
            select.value = values.fontFamily;
            select.setAttribute("aria-label", "Police");
            select.addEventListener("change", () => {
                values.fontFamily = select.value;
                changed(true);
            });

            return [
                block("Presets rapides", presets),
                choice("Thème visuel", THEMES, "theme"),
                choice("Animation", ANIMATIONS, "animation"),
                block("Police", select),
                block("", slider("Taille de la police", "fontSize", 8, 32, 1, v => `${v} px`)),
                block("", toggles(["showColors", "Couleurs pseudo"], ["compactMode", "Mode compact"]))
            ];
        },
        behavior() {
            return [
                block("Affichage", toggles(["showBadges", "Badges"], ["hideBots", "Masquer les bots"], ["hideCommands", "Masquer !cmd"],
                    ["showTimestamps", "Heure"], ["showReplies", "Réponses"], ["highlightFirstMessage", "1er message"])),
                block("",
                    slider("Messages affichés max", "maxMessages", 1, 20, 1, v => v),
                    slider("Durée d'affichage", "messageLifetime", 0, 120, 5, v => (v === "0" ? "Permanent" : `${v} s`)),
                    slider("Limite de caractères", "charLimit", 0, 300, 10, v => (v === "0" ? "Illimité" : `${v} car.`))),
                textList("Tes autres bots", "hiddenBots")
            ];
        },
        roles() {
            return [block("Surbrillance par rôle", ...ROLES.map(([key, label]) => {
                const role = values.roleHighlights[key];
                const color = el("input", "");
                color.type = "color";
                color.value = role.color;
                color.setAttribute("aria-label", `Couleur : ${label}`);
                color.addEventListener("input", () => {
                    role.color = color.value;
                    changed(false);
                });
                return el("div", "ws-role", toggle(label, role, "enabled"), color);
            }))];
        },
        moderation() {
            return [
                textList("Mots filtrés", "moderationWords"),
                choice("Comportement du filtre", [["hide", "Masquer le message"], ["censor", "Censurer le mot"]], "moderationMode"),
                textList("Utilisateurs ignorés", "ignoredUsers"),
                block("", el("p", "ws-state", "Les filtres s'appliquent aux nouveaux messages de l'aperçu."))
            ];
        },
        position() {
            return [
                choice("Position à l'écran", POSITIONS, "position"),
                block("", slider("Largeur du widget", "widgetWidth", 200, 600, 10, v => `${v} px`),
                    el("p", "ws-state", "Dans OBS, règle la source Navigateur sur la largeur du widget + 32 px (412 pour 380), avec environ 600 px de haut."))
            ];
        }
    };

    function render() {
        actions = null;
        head.replaceChildren();

        if (status === "idle") return mount.replaceChildren();
        if (status === "loading") return mount.replaceChildren(el("p", "ws-state", "Chargement des réglages du chat…"));
        if (status === "error") {
            return mount.replaceChildren(el("p", "ws-state", "Réglages indisponibles."), button("ghost-button ws-retry", "Réessayer", load));
        }

        const dirty = el("span", "ws-dirty", el("i", ""), "Modifications non enregistrées");
        const discard = button("ghost-button", "Annuler", () => {
            values = JSON.parse(saved);
            changed(true);
        });
        const save = button("primary-button", "Enregistrer", () => {
            if (!host || !isDirty() || saving) return;
            saving = true;
            pending = JSON.stringify(values);
            update();
            host.postMessage({ type: "widgets.settings.save", widget: "chat", settings: payload() });
        });
        head.append(dirty, discard, save);
        actions = { dirty, discard, save };

        const tabs = el("div", "ws-tabs", ...TABS.map(([id, label]) =>
            button(`ws-tab${tab === id ? " active" : ""}`, label, () => {
                tab = id;
                render();
            })));

        mount.replaceChildren(el("div", "ws",
            message ? el("div", `ws-msg ${message.kind}`, message.text) : null,
            tabs, ...TAB_CONTENT[tab]()));
        update();
    }

    function load() {
        if (!host) return;
        status = "loading";
        render();
        host.postMessage({ type: "widgets.settings.get" });
    }

    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (!msg) return;

            if (msg.type === "widgets.settings" && msg.data && status === "loading") {
                // Site pas encore à jour : sans ce champ, enregistrer écraserait les réglages par les valeurs par défaut.
                if (!msg.data.chat) {
                    status = "error";
                } else {
                    values = normalize(msg.data.chat);
                    saved = JSON.stringify(values);
                    fonts = Array.isArray(msg.data.fonts) ? msg.data.fonts : [];
                    status = "ready";
                }
                render();
            } else if (msg.type === "widgets.settings.error" && status === "loading") {
                status = "error";
                render();
            } else if (msg.type === "widgets.settings.saved" && msg.data && msg.data.widget === "chat") {
                saving = false;
                if (msg.data.ok) saved = pending;
                message = msg.data.ok
                    ? { kind: "ok", text: "Réglages enregistrés : appliqués à ton widget et au site." }
                    : { kind: "error", text: String(msg.data.error || "L'enregistrement a échoué.") };
                render();
            }
        });
    }

    window.TwichifyChatSettings = {
        activate() {
            if (status === "idle") load();
        },
        reset() {
            status = "idle";
            values = null;
            saved = "";
            message = null;
            saving = false;
            tab = "look";
            render();
        }
    };
})();

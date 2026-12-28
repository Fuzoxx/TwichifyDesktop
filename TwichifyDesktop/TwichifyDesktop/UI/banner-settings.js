// Réglages du widget Bandeau. Les limites, presets et logos viennent du site (GET /api/desktop/widget-settings).
// Écriture : POST /api/user/banner-widget-setup, qui nettoie les valeurs comme pour le dashboard.
// L'envoi de logos personnalisés reste sur le site ; ceux déjà enregistrés sont conservés.

(function () {
    const host = window.chrome && window.chrome.webview;
    const mount = document.getElementById("banner-settings");
    const head = document.getElementById("banner-head");
    if (!mount) return;

    const TABS = [["messages", "Messages"], ["look", "Apparence"], ["animation", "Animation"]];
    const MAX_MESSAGES = 10;

    let status = "idle";
    let values = null;
    let saved = "";
    let options = null;
    let fonts = [];
    let tab = "messages";
    let message = null;
    let saving = false;
    let actions = null;

    const isDirty = () => values !== null && JSON.stringify(values) !== saved;
    const filled = () => ({ ...values, messages: values.messages.filter(item => item.text.trim()) });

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

    function block(title, ...children) {
        return el("div", "ws-block", title ? el("h3", "ws-section", title) : null, ...children);
    }

    function changed(redraw) {
        message = null;
        if (redraw) render();
        else update();
    }

    // L'aperçu dessine le bandeau à la taille de la source OBS, puis le réduit pour tenir dans la page.
    function fitPreview() {
        const section = document.getElementById("page-banner");
        const stage = section.querySelector(".widget-stage");
        const frame = section.querySelector(".widget-frame");
        if (!values || !stage.clientWidth) return;

        const width = values.fullWidth ? 1920 : Math.max(400, Number(values.widgetWidth) + 40);
        const scale = Math.min(1, stage.clientWidth / width);
        Object.assign(frame.style, {
            width: `${width}px`,
            height: `${stage.clientHeight / scale}px`,
            transform: `scale(${scale})`,
            transformOrigin: "top left",
            left: `${Math.max(0, (stage.clientWidth - width * scale) / 2)}px`
        });
    }

    function update() {
        if (!actions) return;
        if (window.TwichifyWidgets) window.TwichifyWidgets.preview(filled(), "banner");
        fitPreview();

        const dirty = isDirty();
        actions.dirty.classList.toggle("show", dirty);
        actions.save.disabled = actions.discard.disabled = !dirty || saving;
        actions.save.textContent = saving ? "Enregistrement…" : "Enregistrer";
    }

    function choice(title, key, list) {
        return block(title, el("div", "ws-chips", ...list.map(([value, label]) =>
            button(`ws-chip${values[key] === value ? " active" : ""}`, label, () => {
                values[key] = value;
                changed(true);
            }))));
    }

    function slider(label, key, suffix) {
        const { min, max } = options.limits[key] || { min: 0, max: 100 };
        const output = el("span", "", `${values[key]} ${suffix}`);
        const input = document.createElement("input");
        Object.assign(input, { type: "range", min, max, value: values[key] });
        input.setAttribute("aria-label", label);
        input.addEventListener("input", () => {
            values[key] = Number(input.value);
            output.textContent = `${input.value} ${suffix}`;
            changed(false);
        });
        return el("div", "ws-slider", el("div", "ws-slider-top", label, output), input);
    }

    function toggle(label, key) {
        const input = document.createElement("input");
        input.type = "checkbox";
        input.checked = !!values[key];
        const row = el("label", `ws-toggle${input.checked ? " on" : ""}`, label, input);
        input.addEventListener("change", () => {
            values[key] = input.checked;
            changed(true);
        });
        return row;
    }

    function color(label, key) {
        const input = el("input", "");
        input.type = "color";
        input.value = values[key];
        input.setAttribute("aria-label", label);
        input.addEventListener("input", () => {
            values[key] = input.value;
            changed(false);
        });
        return el("label", "ws-field", el("strong", "", label), input);
    }

    function select(label, list, current, pick) {
        const node = el("select", "ws-text", ...list.map(([value, text]) => new Option(text, value)));
        node.value = current;
        node.setAttribute("aria-label", label);
        node.addEventListener("change", () => pick(node.value));
        return node;
    }

    function messageCard(item, index) {
        const text = el("input", "ws-text");
        text.value = item.text;
        text.maxLength = 140;
        text.placeholder = "Ex : Rejoins la communauté sur Discord";
        text.setAttribute("aria-label", `Texte du message ${index + 1}`);
        text.addEventListener("input", () => {
            item.text = text.value;
            changed(false);
        });

        const icons = [["", "Aucun logo"], ...options.icons.map(icon => [icon.id, icon.label]),
            ...values.customLogos.map(logo => [`custom:${logo.id}`, logo.name])];
        const icon = select(`Logo du message ${index + 1}`, icons, item.icon, value => {
            // Comme sur le site : une plateforme applique aussi ses couleurs de marque.
            const brand = options.icons.find(entry => entry.id === value);
            Object.assign(item, (brand && brand.style) || { icon: value });
            changed(true);
        });

        const move = step => {
            const list = values.messages;
            [list[index], list[index + step]] = [list[index + step], list[index]];
            changed(true);
        };
        const up = button("ws-source-move", "↑", () => move(-1));
        const down = button("ws-source-move", "↓", () => move(1));
        up.disabled = index === 0;
        down.disabled = index === values.messages.length - 1;
        up.setAttribute("aria-label", "Monter le message");
        down.setAttribute("aria-label", "Descendre le message");

        return el("div", "ws-message", text, el("div", "ws-message-row", icon, up, down,
            button("text-button", "Supprimer", () => {
                values.messages.splice(index, 1);
                changed(true);
            })));
    }

    const TAB_CONTENT = {
        messages() {
            const add = button("ghost-button", "+ Ajouter un message", () => {
                const id = (Math.random().toString(36).slice(2) + "00000000").slice(0, 8);
                values.messages.push({ id, text: "", icon: "", textColor: null, backgroundColor: null, backgroundOpacity: null, accentColor: null });
                changed(true);
            });
            add.disabled = values.messages.length >= MAX_MESSAGES;

            return [
                block(`Messages (${values.messages.length} sur ${MAX_MESSAGES})`, ...values.messages.map(messageCard), add),
                block("", el("p", "ws-state", "Les messages vides ne sont pas enregistrés."),
                    button("text-button", "Ajouter un logo personnalisé sur le site", () =>
                        document.getElementById("banner-site").click()))
            ];
        },
        look() {
            const presets = el("div", "ws-chips", ...options.presets.map(preset =>
                button("ws-chip", preset.label, () => {
                    Object.assign(values, preset.values);
                    changed(true);
                })));

            return [
                block("Styles rapides", presets),
                block("Taille", toggle("Pleine largeur", "fullWidth"),
                    values.fullWidth ? null : slider("Largeur", "widgetWidth", "px"),
                    slider("Taille du texte", "fontSize", "px"),
                    slider("Marges haut et bas", "paddingY", "px"),
                    slider("Marges gauche et droite", "paddingX", "px"),
                    slider("Taille du logo", "logoScale", "%"),
                    slider("Arrondi des angles", "borderRadius", "px")),
                block("Police", select("Police", fonts.map(font => [font.id, font.label]), values.fontFamily, value => {
                    values.fontFamily = value;
                    changed(true);
                })),
                choice("Graisse", "fontWeight", [["normal", "Normal"], ["bold", "Gras"], ["black", "Très gras"]]),
                choice("Alignement", "align", [["left", "Gauche"], ["center", "Centré"], ["right", "Droite"]]),
                choice("Position du logo", "logoPosition", [["left", "À gauche"], ["right", "À droite"]]),
                choice("Style du logo", "logoStyle", [["plain", "Logo seul"], ["chip", "Pastille ronde"]]),
                block("Couleurs", color("Texte", "textColor"), color("Fond", "backgroundColor"), color("Accent", "accentColor"),
                    slider("Opacité du fond", "backgroundOpacity", "%"), toggle("Tout en majuscules", "uppercase")),
                choice("Accent", "accentStyle", [["none", "Aucun"], ["left", "Barre à gauche"], ["bottom", "Barre en bas"], ["outline", "Contour"]]),
                choice("Ombre", "shadow", [["none", "Aucune"], ["soft", "Douce"], ["glow", "Lueur"]]),
                block("", slider("Flou derrière le bandeau", "blur", "px"))
            ];
        },
        animation() {
            return [
                choice("Style", "animationStyle", [["fade", "Fondu"], ["slide", "Glissement"], ["pop", "Pop"], ["expand", "Expansion"]]),
                choice("Vitesse", "animationSpeed", [["slow", "Lente"], ["normal", "Normale"], ["fast", "Rapide"]]),
                block("Défilement", slider("Durée de chaque message", "intervalSeconds", "s"),
                    toggle("Ordre aléatoire", "shuffle"), toggle("Barre de progression", "showProgress"))
            ];
        }
    };

    function render() {
        actions = null;
        head.replaceChildren();

        if (status === "idle") return mount.replaceChildren();
        if (status === "loading") return mount.replaceChildren(el("p", "ws-state", "Chargement des réglages du bandeau…"));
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
            values = filled();
            render();
            host.postMessage({ type: "widgets.settings.save", widget: "banner", settings: values });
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

    window.addEventListener("resize", fitPreview);

    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (!msg) return;

            if (msg.type === "widgets.settings" && msg.data && status === "loading") {
                if (!msg.data.banner || !msg.data.bannerOptions) {
                    status = "error";
                } else {
                    values = msg.data.banner;
                    saved = JSON.stringify(values);
                    options = msg.data.bannerOptions;
                    fonts = Array.isArray(msg.data.fonts) ? msg.data.fonts : [];
                    status = "ready";
                }
                render();
            } else if (msg.type === "widgets.settings.error" && status === "loading") {
                status = "error";
                render();
            } else if (msg.type === "widgets.settings.saved" && msg.data && msg.data.widget === "banner") {
                saving = false;
                if (msg.data.ok) saved = JSON.stringify(values);
                message = msg.data.ok
                    ? { kind: "ok", text: "Bandeau enregistré : appliqué à ton widget et au site." }
                    : { kind: "error", text: String(msg.data.error || "L'enregistrement a échoué.") };
                render();
            }
        });
    }

    window.TwichifyBannerSettings = {
        activate() {
            if (status === "idle") load();
            else requestAnimationFrame(fitPreview);
        },
        reset() {
            status = "idle";
            values = null;
            saved = "";
            message = null;
            saving = false;
            tab = "messages";
            render();
        }
    };
})();

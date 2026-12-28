// Filtres de sources audio, conservés localement par Twichify Desktop.

(function () {
    const host = window.chrome && window.chrome.webview;
    const list = document.getElementById("audio-source-list");
    const message = document.getElementById("audio-sources-message");
    if (!list || !message) return;

    function showMessage(text) {
        message.textContent = text || "";
        message.hidden = !text;
    }

    function render(data) {
        showMessage(data.error || "");
        list.replaceChildren();

        const sources = Array.isArray(data.sources) ? data.sources : [];
        if (sources.length === 0) {
            list.append(Object.assign(document.createElement("p"), {
                className: "source-settings-empty",
                textContent: "Aucune source audio détectée. Lance une application audio pour la voir ici."
            }));
            return;
        }

        sources.forEach(source => {
            const label = document.createElement("label");
            label.className = "audio-source-row";

            const description = document.createElement("span");
            const name = document.createElement("strong");
            name.textContent = source.name || "Application audio";
            const appId = document.createElement("small");
            appId.textContent = source.id || "";
            description.append(name, appId);

            const checkbox = document.createElement("input");
            checkbox.type = "checkbox";
            checkbox.checked = Boolean(source.allowed);
            checkbox.setAttribute("aria-label", `Afficher ${source.name || source.id} dans le lecteur Desktop, les statistiques locales et le widget musique`);
            checkbox.addEventListener("change", () => {
                checkbox.disabled = true;
                host.postMessage({
                    type: "audio.sources.set",
                    appId: source.id,
                    allowed: checkbox.checked
                });
            });

            label.append(description, checkbox);
            list.append(label);
        });
    }

    function activate() {
        if (!host) {
            showMessage("Les filtres sont disponibles dans l'application Twichify Desktop.");
            return;
        }
        host.postMessage({ type: "audio.sources.get" });
    }

    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (!msg) return;

            if (msg.type === "audio.sources") {
                render(msg.data || {});
            } else if (msg.type === "audio.sources.error") {
                showMessage(String(msg.data || "L'enregistrement a échoué."));
                activate();
            }
        });
    }

    window.TwichifyAudioSources = { activate };
})();

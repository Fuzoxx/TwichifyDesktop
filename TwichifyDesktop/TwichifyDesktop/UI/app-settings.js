// Réglages Windows de la page Paramètres (enregistrés sur ce PC par C#).

(function () {
    const host = window.chrome && window.chrome.webview;
    const inputs = document.querySelectorAll("[data-app-setting]");

    if (!host) return;

    inputs.forEach(input => {
        input.addEventListener("change", () => {
            host.postMessage({ type: "app.settings.set", key: input.dataset.appSetting, value: input.checked });
        });
    });

    // Notification de mise à jour : progression, puis redémarrage au choix.
    const card = document.createElement("div");
    card.className = "update-card";
    card.hidden = true;
    card.setAttribute("role", "status");
    card.innerHTML = '<strong></strong><p></p><progress max="100"></progress>' +
        '<div><button type="button" class="primary-button">Redémarrer maintenant</button>' +
        '<button type="button" class="ghost-button">Plus tard</button></div>';
    document.body.append(card);

    const [restart, later] = card.querySelectorAll("button");
    let dismissed = "";

    restart.addEventListener("click", () => {
        restart.disabled = true;
        host.postMessage({ type: "app.update.restart" });
    });
    later.addEventListener("click", () => {
        dismissed = card.dataset.version;
        card.hidden = true;
    });

    // Écran plein pendant l'installation, à la place de la fenêtre de l'installateur.
    function showInstalling(version) {
        const screen = document.createElement("div");
        screen.className = "update-screen";
        screen.setAttribute("role", "alert");
        screen.innerHTML = '<img src="logo.svg" alt=""><strong></strong>' +
            "<p>L'application se ferme et se relance toute seule dans quelques secondes.</p><i></i>";
        screen.querySelector("strong").textContent = `Installation de la version ${version}`;
        document.body.append(screen);
    }

    function showUpdate(data) {
        if (data.state === "installing") {
            card.hidden = true;
            showInstalling(data.version);
            return;
        }

        const ready = data.state === "ready";
        if (data.state === "none" || (ready && dismissed === data.version)) {
            card.hidden = true;
            return;
        }

        card.hidden = false;
        card.dataset.version = data.version;
        card.querySelector("strong").textContent = ready
            ? `Version ${data.version} prête`
            : `Téléchargement de la version ${data.version}…`;
        card.querySelector("p").textContent = ready
            ? "Redémarre maintenant, ou elle s'installera au prochain lancement."
            : `${data.progress} %`;
        card.querySelector("progress").value = data.progress;
        card.querySelector("progress").hidden = ready;
        card.querySelector("div").hidden = !ready;
    }

    host.addEventListener("message", event => {
        const msg = event.data;
        if (msg && msg.type === "app.update" && msg.data) showUpdate(msg.data);
        if (!msg || msg.type !== "app.settings" || !msg.data) return;

        if (msg.data.version) document.getElementById("app-version").textContent = `Version ${msg.data.version}`;
        inputs.forEach(input => (input.checked = Boolean(msg.data[input.dataset.appSetting])));
    });

    // Relu à chaque ouverture de la page : le menu de la zone de notification peut avoir changé la valeur.
    const refresh = () => host.postMessage({ type: "app.settings.get" });
    document.querySelectorAll('[data-page="settings"]').forEach(button => button.addEventListener("click", refresh));
    refresh();
})();

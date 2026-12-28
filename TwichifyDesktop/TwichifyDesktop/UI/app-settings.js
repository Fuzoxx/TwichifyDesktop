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

    host.addEventListener("message", event => {
        const msg = event.data;
        if (!msg || msg.type !== "app.settings" || !msg.data) return;

        inputs.forEach(input => (input.checked = Boolean(msg.data[input.dataset.appSetting])));
    });

    // Relu à chaque ouverture de la page : le menu de la zone de notification peut avoir changé la valeur.
    const refresh = () => host.postMessage({ type: "app.settings.get" });
    document.querySelectorAll('[data-page="settings"]').forEach(button => button.addEventListener("click", refresh));
    refresh();
})();

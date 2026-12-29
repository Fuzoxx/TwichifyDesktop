// Petits affichages dérivés d'éléments déjà mis à jour par les autres scripts.

(function () {
    function watch(node, update) {
        if (!node) return;
        new MutationObserver(update).observe(node, { childList: true, characterData: true, subtree: true, attributes: true });
        update();
    }

    // Page Spotify : reprend le morceau et l'état affichés par le lecteur.
    document.querySelectorAll("[data-mirror]").forEach(target => {
        const source = document.getElementById(target.dataset.mirror);
        watch(source, () => (target.textContent = source.textContent));
    });

    // Sources audio : nombre d'applications autorisées.
    const list = document.getElementById("audio-source-list");
    const count = document.getElementById("sources-count");

    function updateCount() {
        const inputs = list.querySelectorAll("input[type=checkbox]");
        const enabled = [...inputs].filter(input => input.checked).length;
        count.textContent = inputs.length ? `${enabled} source(s) autorisée(s) sur ${inputs.length}` : "Aucune source détectée";
    }

    watch(list, updateCount);
    if (list) list.addEventListener("change", updateCount);

    // Guide « Bien démarrer » : masqué une fois les trois étapes faites, ou à la demande.
    const guide = document.getElementById("guide");
    const title = document.getElementById("player-track-title");
    const emptyTitle = title ? title.textContent : "";
    let done = {};

    try {
        done = JSON.parse(localStorage.getItem("guide")) || {};
    } catch {
        // Stockage indisponible : le guide repart de zéro.
    }

    function renderGuide() {
        ["music", "link", "obs"].forEach(step => document.getElementById(`guide-${step}`).classList.toggle("done", !!done[step]));
        guide.hidden = !!done.closed || (!!done.music && !!done.link && !!done.obs);
    }

    function mark(step) {
        if (done[step]) return;
        done[step] = true;
        try {
            localStorage.setItem("guide", JSON.stringify(done));
        } catch {
            // Sans stockage, l'état vaut jusqu'à la fermeture.
        }
        renderGuide();
    }

    watch(title, () => {
        if (title.textContent !== emptyTitle) mark("music");
    });
    document.getElementById("guide-done").addEventListener("click", () => mark("obs"));
    document.getElementById("guide-close").addEventListener("click", () => mark("closed"));

    const host = window.chrome && window.chrome.webview;
    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (msg && msg.type === "widgets.copied" && msg.data && msg.data.ok) mark("link");
        });
    }

    renderGuide();
})();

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
})();

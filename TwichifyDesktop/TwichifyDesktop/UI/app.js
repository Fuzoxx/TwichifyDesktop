// Coque de l'application : navigation, lecteur musical et liens vers le dashboard Twichify.

const host = window.chrome && window.chrome.webview;
const pages = document.querySelectorAll(".page");
const navItems = document.querySelectorAll("[data-page]");
const pageContainer = document.querySelector(".page-container");

function navigateTo(pageName) {
    pages.forEach(page => page.classList.toggle("active", page.id === `page-${pageName}`));
    navItems.forEach(item => item.classList.toggle("active", item.dataset.page === pageName));

    pageContainer.scrollTop = 0;

    // Les pages qui chargent des données ne travaillent que lorsqu'elles sont affichées.
    if (window.TwichifyStats) window.TwichifyStats.setActive(pageName === "statistics");
    if (window.TwichifyWidgets) window.TwichifyWidgets.activate(pageName);
    if (window.TwichifyAudioSources && pageName === "sources") window.TwichifyAudioSources.activate();
}

navItems.forEach(item => item.addEventListener("click", () => navigateTo(item.dataset.page)));

document.querySelectorAll("[data-navigate]").forEach(button =>
    button.addEventListener("click", () => navigateTo(button.dataset.navigate)));

// Ouvre une page du dashboard Twichify dans le navigateur (C# n'accepte qu'une liste fixe de cibles).
document.querySelectorAll("[data-open]").forEach(button =>
    button.addEventListener("click", () => {
        if (host) host.postMessage({ type: "link.open", target: button.dataset.open });
    }));

// ---------- Lecteur musical (données envoyées par le moteur SMTC en C#) ----------

const coverCache = {};

function setText(id, value) {
    const element = document.getElementById(id);
    if (element) element.textContent = value;
}

function setCover(prefix, url) {
    const key = url || "";
    if (coverCache[prefix] === key) return;

    coverCache[prefix] = key;

    const box = document.getElementById(`${prefix}-cover`);
    if (!box) return;

    if (url) {
        const image = document.createElement("img");
        image.alt = "";
        image.src = url;
        box.replaceChildren(image);
    } else {
        const placeholder = document.createElement("div");
        placeholder.className = "album-placeholder";
        placeholder.textContent = "♫";
        box.replaceChildren(placeholder);
    }
}

function setPlayer(prefix, data, playbackText) {
    setText(`${prefix}-track-title`, data.connected ? (data.title || "Titre inconnu") : "Aucune musique détectée");
    setText(`${prefix}-track-artist`, data.connected ? (data.artist || "Artiste inconnu") : (prefix === "home" ? "Lance une source audio compatible." : "En attente d'une source audio"));
    setText(`${prefix}-track-album`, data.connected ? (data.album || "") : "");
    setText(`${prefix}-position`, data.connected ? data.position : "00:00");
    setText(`${prefix}-duration`, data.connected ? data.duration : "--:--");
    setText(`${prefix}-playback-status`, playbackText);

    const progress = document.getElementById(`${prefix}-progress`);
    if (progress) progress.style.width = `${data.connected ? Math.min(100, Math.max(0, data.progress)) : 0}%`;

    const dot = document.getElementById(`${prefix}-playback-dot`);
    if (dot) dot.classList.toggle("online", Boolean(data.connected && data.isPlaying));

    setCover(prefix, data.connected ? data.cover : null);
}

function updateSpotify(data) {
    const playbackText = !data.connected ? "En attente" : data.isPlaying ? "Lecture en cours" : "En pause";

    setPlayer("home", data, playbackText);
    setPlayer("player", data, playbackText);

    const sourceName = data.sourceName || "Source audio";
    setText("spotify-status", data.connected ? `${sourceName} détecté` : "Source audio en attente");
    setText("spotify-pill", data.connected ? sourceName : "En attente");

    ["spotify-dot", "spotify-detail-dot"].forEach(id => {
        const dot = document.getElementById(id);
        if (dot) dot.classList.toggle("online", Boolean(data.connected));
    });
}

navigateTo("home");

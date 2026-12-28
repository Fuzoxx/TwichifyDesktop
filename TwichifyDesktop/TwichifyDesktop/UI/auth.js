// Connexion Twichify : écran d'accueil verrouillant l'application tant que l'utilisateur n'est pas connecté.
// Les noms et URLs d'avatar viennent du serveur : tout passe par textContent / propriétés DOM, jamais par innerHTML.

(function () {
    const host = window.chrome && window.chrome.webview;
    const views = ["checking", "signedOut", "waiting"];

    let received = false;
    let lastStatus = "checking";
    let expiryInterval = null;

    const $ = id => document.getElementById(id);

    function post(type) {
        if (host) host.postMessage({ type });
    }

    // ---------- Avatars ----------

    function initialOf(name) {
        const letter = (name || "").trim().charAt(0);
        return letter ? letter.toUpperCase() : "T";
    }

    function setAvatar(element, user) {
        if (!element) return;

        const fallback = () => element.replaceChildren(document.createTextNode(initialOf(user && user.name)));
        const image = user && typeof user.image === "string" ? user.image : "";

        if (!image.startsWith("https://")) {
            fallback();
            return;
        }

        const img = document.createElement("img");
        img.alt = "";
        img.referrerPolicy = "no-referrer";
        img.onerror = fallback;
        img.src = image;
        element.replaceChildren(img);
    }

    // ---------- Affichage ----------

    function showGateView(status) {
        views.forEach(name => {
            const view = $(`gate-${name}`);
            if (view) view.hidden = name !== status;
        });
    }

    function showExpiry(expiresAt) {
        if (expiryInterval) clearInterval(expiryInterval);
        expiryInterval = null;

        const expiry = Date.parse(expiresAt || "");
        const label = $("gate-expiry");
        if (!label || !Number.isFinite(expiry)) return;
        const status = $("gate-waiting-message");
        const statusRow = status && status.closest(".gate-waiting-row");

        const update = () => {
            const seconds = Math.max(0, Math.ceil((expiry - Date.now()) / 1000));
            const expired = seconds === 0;
            label.textContent = expired
                ? "expiré"
                : `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
            label.dataset.expired = String(expired);
            if (statusRow) statusRow.classList.toggle("is-expired", expired);
            if (status) {
                status.textContent = expired
                    ? "Code expiré. Vérification de la demande…"
                    : "En attente de ton autorisation…";
            }
            if (seconds === 0 && expiryInterval) {
                clearInterval(expiryInterval);
                expiryInterval = null;
            }
        };

        update();
        expiryInterval = setInterval(update, 1000);
    }

    function applySignedIn(state) {
        const user = state.user || {};
        const name = user.name || "Compte Twichify";

        setAvatar($("sidebar-avatar"), user);
        setAvatar($("welcome-avatar"), user);
        setAvatar($("account-avatar"), user);
        setAvatar($("twitch-avatar"), user);

        $("sidebar-account-name").textContent = name;
        $("account-name").textContent = name;
        $("twitch-name").textContent = name;
        $("account-device").textContent = state.deviceName || "Cet ordinateur";
        $("account-offline-row").hidden = !state.offline;

        const title = $("welcome-title");
        const dot = document.createElement("span");
        dot.className = "purple";
        dot.textContent = ".";
        title.replaceChildren(document.createTextNode(user.name ? `Bienvenue, ${user.name}` : "Bienvenue sur Twichify"), dot);
    }

    function applyState(state) {
        if (!state || typeof state.status !== "string") return;

        received = true;

        const signedIn = state.status === "signedIn";
        document.body.classList.toggle("locked", !signedIn);

        if (signedIn) {
            applySignedIn(state);
        } else {
            showGateView(state.status);

            // Déconnecté : on vide les aperçus de widgets (leur lien contient le jeton du compte).
            if (window.TwichifyWidgets) window.TwichifyWidgets.reset();

            if (lastStatus === "signedIn" && typeof navigateTo === "function") {
                navigateTo("home");
            }
        }

        if (state.status === "waiting") {
            $("gate-code").textContent = state.userCode || "----";
            $("gate-device-name").textContent = state.deviceName || "Cet ordinateur";
            showExpiry(state.expiresAt);
        } else {
            showExpiry(null);
        }

        const error = $("gate-error");
        if (state.status === "signedOut" && state.error) {
            error.textContent = state.error;
            error.hidden = false;
        } else {
            error.hidden = true;
        }

        $("gate-login").disabled = false;
        $("gate-login").textContent = "Continuer avec Twitch";
        lastStatus = state.status;
    }

    // ---------- Actions ----------

    $("gate-login").addEventListener("click", () => {
        $("gate-login").disabled = true;
        $("gate-login").textContent = "Préparation de la connexion…";
        $("gate-error").hidden = true;
        post("auth.login");
    });

    $("gate-reopen").addEventListener("click", () => post("auth.reopen"));
    $("gate-cancel").addEventListener("click", () => post("auth.cancel"));
    $("account-logout").addEventListener("click", () => post("auth.logout"));

    // ---------- Communication avec C# ----------

    if (!host) {
        // Ouverture de index.html hors de l'application : on reste sur l'écran de connexion.
        showGateView("signedOut");
        return;
    }

    host.addEventListener("message", event => {
        const message = event.data;
        if (message && message.type === "auth") applyState(message.data);
    });

    // Le pont C# n'est prêt qu'une fois la page chargée : on redemande l'état jusqu'à la première réponse.
    showGateView("checking");
    post("auth.state");

    const retry = setInterval(() => {
        if (received) {
            clearInterval(retry);
            return;
        }
        post("auth.state");
    }, 600);
})();

// Page Statistiques de Twichify Desktop : mêmes onglets et mêmes indicateurs que la page Stats du site,
// calculés localement (SQLite). Le rapport arrive de C# ; tout le texte passe par textContent (jamais innerHTML
// pour des données), les seules chaînes HTML/SVG injectées sont les icônes constantes ci-dessous.

(function () {
    const host = window.chrome && window.chrome.webview;
    const root = document.getElementById("stats-root");
    const SVG_NS = "http://www.w3.org/2000/svg";
    const MIN_PLAY_MS = 15000; // même seuil que le site : en dessous, l'écoute est un skip

    const PERIODS = [["7d", "7 jours"], ["30d", "30 jours"], ["90d", "90 jours"], ["all", "Tout"]];
    const TABS = [
        ["overview", "Vue d'ensemble", "layout"],
        ["rankings", "Classements", "trophy"],
        ["habits", "Habitudes", "clock"],
        ["history", "Historique", "history"]
    ];
    const WEEKDAYS = ["Lun", "Mar", "Mer", "Jeu", "Ven", "Sam", "Dim"];
    const DAY_PARTS = [
        { label: "Matin", range: "6 h – 12 h", from: 6, to: 12, icon: "sunrise" },
        { label: "Après-midi", range: "12 h – 18 h", from: 12, to: 18, icon: "sun" },
        { label: "Soirée", range: "18 h – 24 h", from: 18, to: 24, icon: "sunset" },
        { label: "Nuit", range: "0 h – 6 h", from: 0, to: 6, icon: "moon" }
    ];

    const ICONS = {
        headphones: '<path d="M3 14v-2a9 9 0 0 1 18 0v2"/><rect x="3" y="14" width="4" height="7" rx="1.5"/><rect x="17" y="14" width="4" height="7" rx="1.5"/>',
        list: '<path d="M3 6h11M3 12h11M3 18h6"/><circle cx="17" cy="17" r="2.5"/><path d="M19.5 17V6l3 1"/>',
        music: '<path d="M9 18V5l11-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="17" cy="16" r="3"/>',
        mic: '<rect x="9" y="2" width="6" height="12" rx="3"/><path d="M5 11a7 7 0 0 0 14 0M12 18v4"/>',
        skip: '<path d="M5 4l10 8-10 8z"/><path d="M19 5v14"/>',
        flame: '<path d="M12 3c1 3 5 5 5 10a5 5 0 0 1-10 0c0-2 1-3 2-4 .3 1.5 1 2 2 2 0-3-1-5 1-8z"/>',
        hourglass: '<path d="M6 2h12M6 22h12M7 2c0 6 5 7 5 10s-5 4-5 10M17 2c0 6-5 7-5 10s5 4 5 10"/>',
        clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
        sparkles: '<path d="M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8z"/><path d="M19 16v4M17 18h4"/>',
        history: '<path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5M12 7v5l3 2"/>',
        layout: '<rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/>',
        trophy: '<path d="M8 21h8M12 17v4M7 4h10v5a5 5 0 0 1-10 0z"/><path d="M17 5h3v2a3 3 0 0 1-3 3M7 5H4v2a3 3 0 0 0 3 3"/>',
        calendar: '<rect x="3" y="4" width="18" height="17" rx="2"/><path d="M3 9h18M8 2v4M16 2v4"/>',
        grid: '<rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><rect x="14" y="14" width="7" height="7" rx="1"/>',
        sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
        moon: '<path d="M21 13A9 9 0 1 1 11 3a7 7 0 0 0 10 10z"/>',
        sunrise: '<path d="M12 2v6M9 5l3-3 3 3M5 16a7 7 0 0 1 14 0M2 20h20"/>',
        sunset: '<path d="M12 8V2M9 5l3 3 3-3M5 16a7 7 0 0 1 14 0M2 20h20"/>',
        up: '<path d="M3 17l6-6 4 4 8-8M15 7h6v6"/>',
        down: '<path d="M3 7l6 6 4-4 8 8M15 17h6v-6"/>',
        disc: '<circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="2.5"/>',
        trash: '<path d="M3 6h18M8 6V4h8v2M6 6l1 15h10l1-15"/>',
        activity: '<path d="M3 12h4l3-8 4 16 3-8h4"/>'
    };

    const state = {
        period: "30d",
        tab: "overview",
        metric: "plays",
        hideSkips: false,
        limit: 20,
        data: null,
        error: null,
        resetArmed: false
    };

    let timer = null;
    let lastRaw = "";
    let armTimer = null;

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

    function ico(name) {
        const svg = document.createElementNS(SVG_NS, "svg");
        svg.setAttribute("viewBox", "0 0 24 24");
        svg.setAttribute("class", "ico");
        svg.innerHTML = ICONS[name] || ICONS.disc; // constantes ci-dessus uniquement
        return svg;
    }

    function button(className, children, onClick) {
        const node = el("button", className, ...children);
        node.type = "button";
        node.addEventListener("click", onClick);
        return node;
    }

    // ---------- Formats ----------

    const numberFormat = new Intl.NumberFormat("fr-FR");

    function fmtInt(value) {
        return numberFormat.format(Math.round(value));
    }

    function pad(value) {
        return String(value).padStart(2, "0");
    }

    function fmtDuration(ms) {
        const total = Math.max(0, Math.round(ms / 1000));
        const hours = Math.floor(total / 3600);
        const minutes = Math.floor((total % 3600) / 60);

        if (hours > 0) return `${hours} h ${pad(minutes)}`;
        if (minutes > 0) return `${minutes} min`;
        return `${total} s`;
    }

    function fmtHours(ms) {
        return `${(ms / 3600000).toLocaleString("fr-FR", { maximumFractionDigits: 1 })} h`;
    }

    function dayKey(date) {
        return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
    }

    function parseDay(key) {
        const [y, m, d] = key.split("-").map(Number);
        return new Date(y, m - 1, d);
    }

    function fmtRelative(iso) {
        const date = new Date(iso);
        const minutes = Math.floor((Date.now() - date.getTime()) / 60000);

        if (minutes < 1) return "à l'instant";
        if (minutes < 60) return `il y a ${minutes} min`;

        const hours = Math.floor(minutes / 60);
        if (hours < 24) return `il y a ${hours} h`;

        const days = Math.floor(hours / 24);
        if (days === 1) return "hier";
        if (days < 7) return `il y a ${days} j`;

        return date.toLocaleDateString("fr-FR", { day: "numeric", month: "short" });
    }

    function fmtDate(iso) {
        return new Date(iso).toLocaleDateString("fr-FR", { day: "numeric", month: "long", year: "numeric" });
    }

    // ---------- Pochettes ----------

    function coverUrl(report, key) {
        const url = key && report.covers ? report.covers[key] : null;
        return typeof url === "string" && url.startsWith("data:image/") ? url : null;
    }

    function cover(report, key, size, extraClass) {
        const box = el("div", `sx-cover ${extraClass || ""}`.trim());
        box.style.width = `${size}px`;
        box.style.height = `${size}px`;

        const url = coverUrl(report, key);

        if (url) {
            const img = document.createElement("img");
            img.alt = "";
            img.src = url;
            box.append(img);
        } else {
            box.style.fontSize = `${Math.round(size * 0.45)}px`;
            box.append(ico("disc"));
        }

        return box;
    }

    // ---------- Briques ----------

    function delta(current, previous) {
        if (previous === null || previous === undefined || previous === 0) return null;

        const pct = Math.round(((current - previous) / previous) * 100);
        const kind = pct > 0 ? "up" : pct < 0 ? "down" : "flat";
        const badge = el("span", `sx-delta ${kind}`);

        if (kind !== "flat") badge.append(ico(kind));
        badge.append(`${pct > 0 ? "+" : ""}${pct} %`);

        return el("span", "", badge, " vs période précédente");
    }

    function sparkline(values, color) {
        const svg = document.createElementNS(SVG_NS, "svg");
        svg.setAttribute("viewBox", "0 0 100 30");
        svg.setAttribute("preserveAspectRatio", "none");
        svg.setAttribute("class", "sx-spark");

        if (values.length < 2) return svg;

        const max = Math.max(...values, 1);
        const points = values.map((v, i) => [(i / (values.length - 1)) * 100, 28 - (v / max) * 26]);
        const line = "M" + points.map(p => `${p[0].toFixed(1)} ${p[1].toFixed(1)}`).join(" L");

        const area = document.createElementNS(SVG_NS, "path");
        area.setAttribute("d", `${line} L100 30 L0 30 Z`);
        area.setAttribute("fill", color);
        area.setAttribute("opacity", "0.12");

        const path = document.createElementNS(SVG_NS, "path");
        path.setAttribute("d", line);
        path.setAttribute("fill", "none");
        path.setAttribute("stroke", color);
        path.setAttribute("stroke-width", "1.5");
        path.setAttribute("vector-effect", "non-scaling-stroke");
        path.setAttribute("stroke-linecap", "round");
        path.setAttribute("stroke-linejoin", "round");

        svg.append(area, path);
        return svg;
    }

    function kpi(tone, icon, label, value, sub, spark) {
        const card = el("div", `sx-kpi tone-${tone}`);
        card.append(
            el("div", "sx-tile", ico(icon)),
            el("div", "sx-kpi-label", label),
            el("div", "sx-kpi-value", value),
            el("div", "sx-kpi-sub", sub)
        );

        if (spark) card.append(spark);
        return card;
    }

    function panel(title, icon, right, ...children) {
        const head = el("div", "sx-panel-head");
        head.append(el("h3", "sx-panel-title", el("span", "sx-panel-icon", ico(icon)), title));
        if (right) head.append(right);

        return el("div", "sx-panel", head, ...children);
    }

    function toggle(options, current, onChange) {
        const box = el("div", "sx-toggle");

        options.forEach(([value, label]) => {
            const node = button(value === current ? "active" : "", [label], () => onChange(value));
            box.append(node);
        });

        return box;
    }

    function muted(text) {
        return el("p", "sx-muted", text);
    }

    // ---------- Bandeau ----------

    function renderHead(report) {
        const last = report.header.lastTrack;
        const box = el("div", "sx-head");

        const backdrop = last ? coverUrl(report, last.coverKey) : null;

        if (backdrop) {
            const img = document.createElement("img");
            img.className = "sx-head-bg";
            img.alt = "";
            img.src = backdrop;
            box.append(img);
        }

        box.append(el("div", "sx-head-shade"));

        const inner = el("div", "sx-head-inner");
        inner.append(cover(report, last ? last.coverKey : null, 96, "big"));

        const text = el("div", "sx-head-text");

        if (last) {
            text.append(
                el("div", "kicker", "Dernier morceau écouté"),
                el("h2", "", last.title),
                el("p", "", last.artist),
                el("small", "", fmtRelative(last.playedAt))
            );
        } else {
            text.append(el("div", "kicker", "Twichify Desktop"), el("h2", "", "Tes statistiques d'écoute"), el("p", "", "Écoute de la musique sur Spotify pour les voir apparaître ici."));
        }

        const totals = el("div", "sx-head-totals");
        totals.append(
            el("div", "", el("span", "", ico("clock"), "Temps total écouté"), el("strong", "", fmtDuration(report.header.totalMsListened))),
            el("div", "", el("span", "", ico("music"), "Morceaux écoutés"), el("strong", "", fmtInt(report.header.totalTracksPlayed)))
        );

        const since = report.trackingSince ? `Suivi depuis le ${fmtDate(report.trackingSince)} · ` : "";
        totals.append(el("small", "", `${since}historique conservé 180 jours sur cet ordinateur.`));

        inner.append(text, totals);
        box.append(inner);
        return box;
    }

    // ---------- Barre d'onglets ----------

    function renderBar() {
        const tabs = el("div", "sx-tabs");

        TABS.forEach(([id, label, icon]) => {
            tabs.append(button(`sx-tab${state.tab === id ? " active" : ""}`, [ico(icon), label], () => {
                state.tab = id;
                render();
            }));
        });

        const periods = el("div", "sx-periods");

        PERIODS.forEach(([id, label]) => {
            periods.append(button(`sx-period${state.period === id ? " active" : ""}`, [label], () => {
                if (state.period === id) return;
                state.period = id;
                state.limit = 20;
                lastRaw = "";
                refresh();
            }));
        });

        const reset = button("sx-reset", [ico("trash"), state.resetArmed ? "Confirmer la suppression ?" : "Réinitialiser"], () => {
            if (!state.resetArmed) {
                state.resetArmed = true;
                clearTimeout(armTimer);
                armTimer = setTimeout(() => {
                    state.resetArmed = false;
                    render();
                }, 4000);
                render();
                return;
            }

            clearTimeout(armTimer);
            state.resetArmed = false;
            if (host) host.postMessage({ type: "stats.reset" });
        });

        const right = el("div", "sx-bar-right");
        right.style.display = "flex";
        right.style.gap = "10px";
        right.style.flexWrap = "wrap";
        right.append(periods, reset);

        return el("div", "sx-bar", tabs, right);
    }

    // ---------- Jours ----------

    function buildDays(report) {
        const byDate = new Map(report.daily.map(d => [d.date, d]));

        const today = new Date();
        today.setHours(0, 0, 0, 0);

        let count = { "7d": 7, "30d": 30, "90d": 90 }[report.period];

        if (!count) {
            const first = report.daily.length > 0 ? parseDay(report.daily[0].date) : today;
            count = Math.min(180, Math.max(7, Math.round((today - first) / 86400000) + 1));
        }

        const days = [];

        for (let i = count - 1; i >= 0; i--) {
            const date = new Date(today);
            date.setDate(date.getDate() - i);

            const key = dayKey(date);
            const row = byDate.get(key);

            days.push({ date: key, plays: row ? row.plays : 0, msPlayed: row ? row.msPlayed : 0 });
        }

        return days;
    }

    function niceMax(value) {
        if (value <= 0) return 1;

        const power = Math.pow(10, Math.floor(Math.log10(value)));
        const n = value / power;
        const step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;

        return step * power;
    }

    // ---------- Vue d'ensemble ----------

    function renderDailyChart(report) {
        const days = buildDays(report);
        const isPlays = state.metric === "plays";

        const maxMs = Math.max(...days.map(d => d.msPlayed), 0);
        const useHours = maxMs >= 3600000;
        const unitMs = useHours ? 3600000 : 60000;

        const value = d => (isPlays ? d.plays : d.msPlayed / unitMs);
        const total = days.reduce((sum, d) => sum + (isPlays ? d.plays : d.msPlayed), 0);
        const average = days.reduce((sum, d) => sum + value(d), 0) / days.length;
        const top = niceMax(Math.max(...days.map(value), 0));

        const fmtAxis = v => (isPlays ? fmtInt(v) : `${v.toLocaleString("fr-FR", { maximumFractionDigits: 1 })} ${useHours ? "h" : "min"}`);
        const fmtValue = d => (isPlays
            ? `${fmtInt(d.plays)} écoute${d.plays > 1 ? "s" : ""}`
            : fmtDuration(d.msPlayed));

        const control = toggle([["plays", "Écoutes"], ["time", "Temps"]], state.metric, v => {
            state.metric = v;
            render();
        });

        const topLine = el("div", "sx-chart-top");
        topLine.append(
            el("div", "", el("strong", "", isPlays ? fmtInt(total) : fmtHours(total)), isPlays ? "écoutes sur la période" : "d'écoute sur la période"),
            el("div", "", "Moyenne ", el("b", "", isPlays ? `${average.toLocaleString("fr-FR", { maximumFractionDigits: 1 })} / jour` : `${fmtDuration(average * unitMs)} / jour`))
        );

        const plot = el("div", "sx-plot");

        [0, 50, 100].forEach(pct => {
            const line = el("div", "sx-gridline");
            line.style.top = `${pct}%`;
            plot.append(line);
        });

        if (average > 0) {
            const avg = el("div", "sx-avgline");
            avg.style.bottom = `${Math.min(100, (average / top) * 100)}%`;
            plot.append(avg);
        }

        const cols = el("div", "sx-cols");

        days.forEach(d => {
            const v = value(d);
            const bar = el("div", "sx-col-bar");
            bar.style.height = v > 0 ? `${Math.max(3, (v / top) * 100)}%` : "0%";

            const tip = el("div", "sx-tip", el("b", "", fmtValue(d)), el("span", "", parseDay(d.date).toLocaleDateString("fr-FR", { weekday: "short", day: "numeric", month: "short" })));
            cols.append(el("div", "sx-col", tip, bar));
        });

        plot.append(cols);

        const yaxis = el("div", "sx-yaxis", el("span", "", fmtAxis(top)), el("span", "", fmtAxis(top / 2)), el("span", "", fmtAxis(0)));
        const chart = el("div", "sx-chart", yaxis, plot);

        const xaxis = el("div", "sx-xaxis");
        const step = Math.ceil(days.length / 6);

        days.forEach((d, i) => {
            xaxis.append(el("span", "", i % step === 0 ? parseDay(d.date).toLocaleDateString("fr-FR", { day: "numeric", month: "short" }) : ""));
        });

        return panel("Activité par jour", "activity", control, topLine, chart, xaxis);
    }

    function renderDiscoveries(report) {
        const d = report.discoveries;
        if (!d) return null;

        const body = el("div", "sx-discover");

        body.append(el("div", "sx-discover-count", el("strong", "", fmtInt(d.count)), el("span", "", d.count > 1 ? "nouveaux artistes sur la période" : "nouvel artiste sur la période")));

        if (d.top.length > 0) {
            const list = el("ul", "sx-discover-list");

            d.top.forEach(a => {
                list.append(el("li", "",
                    cover(report, a.coverKey, 44, "round"),
                    el("div", "", el("strong", "", a.artist), el("small", "", `${fmtInt(a.plays)} écoute${a.plays > 1 ? "s" : ""}`))));
            });

            body.append(list);
        }

        return panel("Découvertes", "sparkles", null, body);
    }

    function renderOverview(report) {
        const t = report.totals;
        const p = report.previous;
        const days = buildDays(report);
        const s = report.sessions;

        const avgPerDay = days.length > 0 ? t.msPlayed / days.length : 0;

        const primary = el("div", "sx-grid4");
        primary.append(
            kpi("purple", "headphones", "Temps d'écoute", fmtHours(t.msPlayed),
                delta(t.msPlayed, p ? p.msPlayed : null) || `${fmtDuration(avgPerDay)} par jour en moyenne`,
                sparkline(days.map(d => d.msPlayed), "#a855f7")),
            kpi("sky", "list", "Écoutes", fmtInt(t.plays),
                delta(t.plays, p ? p.plays : null) || `${fmtInt(t.distinctTracks)} morceau${t.distinctTracks > 1 ? "x" : ""} différent${t.distinctTracks > 1 ? "s" : ""}`,
                sparkline(days.map(d => d.plays), "#0ea5e9")),
            kpi("emerald", "mic", "Artistes", fmtInt(t.distinctArtists),
                `${fmtInt(t.distinctTracks)} morceau${t.distinctTracks > 1 ? "x" : ""} différent${t.distinctTracks > 1 ? "s" : ""}`),
            kpi("amber", "skip", "Skips", `${t.skipRate} %`,
                `${fmtInt(t.skipped)} morceau${t.skipped > 1 ? "x" : ""} passé${t.skipped > 1 ? "s" : ""} avant 15 s`)
        );

        const secondary = el("div", "sx-grid3");
        secondary.append(
            kpi("amber", "flame", "Série en cours", `${fmtInt(report.streak.current)} jour${report.streak.current > 1 ? "s" : ""}`,
                `Record : ${fmtInt(report.streak.longest)} jour${report.streak.longest > 1 ? "s" : ""} d'affilée`),
            kpi("purple", "hourglass", "Session moyenne", s.count > 0 ? fmtDuration(s.avgMs) : "—",
                `${fmtInt(s.count)} session${s.count > 1 ? "s" : ""}${s.capped ? " (limitée aux plus anciennes)" : ""}`),
            kpi("sky", "clock", "Plus longue session", s.longest ? fmtDuration(s.longest.ms) : "—",
                s.longest ? `Le ${fmtDate(s.longest.startedAt)}` : "Pas encore de données")
        );

        return [primary, secondary, renderDailyChart(report), renderDiscoveries(report)];
    }

    // ---------- Classements ----------

    function rankItem(index, coverNode, title, subtitle, share, tone, big, small) {
        const rank = el("span", `sx-rank-n${index < 3 ? ` r${index + 1}` : ""}`, String(index + 1));

        const meter = el("div", `sx-meter ${tone || ""}`.trim());
        const fill = el("div", "");
        fill.style.width = `${Math.max(3, share * 100)}%`;
        meter.append(fill);

        return el("li", "",
            rank,
            coverNode,
            el("div", "sx-rank-body", el("strong", "", title), el("small", "", subtitle), meter),
            el("div", "sx-rank-side", el("b", "", big), el("span", "", small)));
    }

    function renderRankings(report) {
        const artists = report.topArtists;
        const tracks = report.topTracks;

        const maxArtist = Math.max(...artists.map(a => a.plays), 1);
        const maxTrack = Math.max(...tracks.map(t => t.plays), 1);

        const artistList = el("ol", "sx-rank");
        artists.forEach((a, i) => artistList.append(rankItem(
            i, cover(report, a.coverKey, 44, "round"), a.artist,
            `${fmtInt(a.distinctTracks)} morceau${a.distinctTracks > 1 ? "x" : ""} · ${fmtDuration(a.msPlayed)}`,
            a.plays / maxArtist, "", fmtInt(a.plays), "écoutes")));

        const trackList = el("ol", "sx-rank");
        tracks.forEach((t, i) => trackList.append(rankItem(
            i, cover(report, t.coverKey, 44, ""), t.title, t.artist,
            t.plays / maxTrack, "green", fmtInt(t.plays), fmtRelative(t.lastPlayedAt))));

        const grid = el("div", "sx-grid2");
        grid.append(
            panel("Artistes les plus écoutés", "mic", null, artists.length > 0 ? artistList : muted("Pas encore de données.")),
            panel("Morceaux les plus écoutés", "music", null, tracks.length > 0 ? trackList : muted("Pas encore de données.")));

        return [grid];
    }

    // ---------- Habitudes ----------

    function renderHeatmap(report) {
        const heat = report.heatmap;
        const max = Math.max(...heat.flat(), 0);

        const inner = el("div", "sx-heat-inner");
        const hours = el("div", "sx-heat-hours");

        for (let h = 0; h < 24; h++) hours.append(el("span", "", h % 3 === 0 ? String(h) : ""));
        inner.append(hours);

        heat.forEach((row, d) => {
            const line = el("div", "sx-heat-row", el("span", "", WEEKDAYS[d]));

            row.forEach((count, h) => {
                const cell = el("div", "sx-heat-cell");
                cell.style.background = count > 0 && max > 0
                    ? `rgba(168, 85, 247, ${(0.12 + 0.88 * (count / max)).toFixed(2)})`
                    : "rgba(255, 255, 255, 0.04)";
                cell.title = `${WEEKDAYS[d]} ${h} h — ${fmtInt(count)} écoute${count > 1 ? "s" : ""}`;
                line.append(cell);
            });

            inner.append(line);
        });

        const legend = el("div", "sx-heat-legend", "Moins");

        [0.04, 0.25, 0.5, 0.75, 1].forEach(a => {
            const box = el("i", "");
            box.style.background = a === 0.04 ? "rgba(255,255,255,0.04)" : `rgba(168, 85, 247, ${a})`;
            legend.append(box);
        });

        legend.append("Plus");

        return panel("Carte de chaleur", "grid", null,
            el("div", "sx-heat", inner, legend),
            el("p", "sx-note", "Nombre d'écoutes par jour de la semaine et par heure, dans le fuseau horaire de ton ordinateur."));
    }

    function renderDayParts(report) {
        const byHour = report.activityByHour.map(h => h.plays);
        const total = byHour.reduce((a, b) => a + b, 0);

        const body = el("div", "");

        DAY_PARTS.forEach(part => {
            let plays = 0;
            for (let h = part.from; h < part.to; h++) plays += byHour[h] || 0;

            const share = total > 0 ? plays / total : 0;
            const meter = el("div", "sx-meter");
            const fill = el("div", "");
            fill.style.width = `${share * 100}%`;
            meter.append(fill);

            body.append(el("div", "sx-part",
                el("div", "sx-part-top",
                    el("span", "", ico(part.icon), part.label, el("small", "", part.range)),
                    el("b", "", `${Math.round(share * 100)} %`)),
                meter));
        });

        return panel("Moments de la journée", "sun", null, total > 0 ? body : muted("Pas encore de données."));
    }

    function miniBars(values, labels, green) {
        const max = Math.max(...values, 1);
        const box = el("div", `sx-mini-bars${green ? " green" : ""}`);

        values.forEach((v, i) => {
            const bar = el("i", "");
            bar.style.height = v > 0 ? `${Math.max(4, (v / max) * 100)}%` : "0%";
            bar.title = `${labels[i] || i} — ${fmtInt(v)} écoute${v > 1 ? "s" : ""}`;

            const column = el("div", "", bar);
            if (labels[i] !== undefined && labels[i] !== "") column.append(el("em", "", labels[i]));
            box.append(column);
        });

        return box;
    }

    function renderWeekdays(report) {
        const totals = report.heatmap.map(row => row.reduce((a, b) => a + b, 0));
        const hasData = totals.some(v => v > 0);

        return panel("Jours de la semaine", "calendar", null, hasData ? miniBars(totals, WEEKDAYS, true) : muted("Pas encore de données."));
    }

    function renderHours(report) {
        const values = report.activityByHour.map(h => h.plays);
        const labels = values.map((_, h) => (h % 3 === 0 ? String(h) : ""));
        const hasData = values.some(v => v > 0);

        return panel("Activité par heure", "clock", null, hasData ? miniBars(values, labels, false) : muted("Pas encore de données."));
    }

    function renderHabits(report) {
        const grid = el("div", "sx-grid2");
        grid.append(renderDayParts(report), renderWeekdays(report));

        return [renderHeatmap(report), grid, renderHours(report)];
    }

    // ---------- Historique ----------

    function renderHistory(report) {
        const shown = report.recent.filter(r => !(state.hideSkips && r.msPlayed < MIN_PLAY_MS));

        const check = el("label", "sx-check");
        const input = document.createElement("input");
        input.type = "checkbox";
        input.checked = state.hideSkips;
        input.addEventListener("change", () => {
            state.hideSkips = input.checked;
            render();
        });
        check.append(input, "Masquer les skips");

        const body = el("div", "");

        if (shown.length === 0) {
            body.append(muted("Aucune écoute à afficher."));
        } else {
            const list = el("ul", "sx-recent");

            shown.forEach(r => {
                const skipped = r.msPlayed < MIN_PLAY_MS;

                const item = el("li", skipped ? "skipped" : "",
                    cover(report, r.coverKey, 40, ""),
                    el("div", "sx-recent-text", r.title, " ", el("em", "", `— ${r.artist}`)),
                    skipped ? el("span", "sx-badge", "Skip") : null,
                    el("span", "sx-recent-time", fmtDuration(r.msPlayed)),
                    el("span", "sx-recent-when", fmtRelative(r.playedAt)));

                list.append(item);
            });

            body.append(list);
        }

        if (report.recent.length >= state.limit && state.limit < 100) {
            body.append(button("sx-more", ["Voir plus"], () => {
                state.limit = Math.min(100, state.limit + 20);
                lastRaw = "";
                refresh();
            }));
        }

        return [panel("Historique d'écoute", "history", check, body)];
    }

    // ---------- Rendu principal ----------

    function message(icon, title, text) {
        const box = el("div", "sx-empty", el("div", "ico", ico(icon)), el("p", "", title));
        if (text) box.append(el("p", "", text));
        return box;
    }

    function render() {
        if (state.error) {
            root.replaceChildren(el("div", "sx", message("activity", "Statistiques indisponibles", state.error)));
            return;
        }

        if (!state.data) {
            const loading = el("div", "sx");

            for (const height of [140, 44, 220]) {
                const block = el("div", "sx-skeleton");
                block.style.height = `${height}px`;
                loading.append(block);
            }

            root.replaceChildren(loading);
            return;
        }

        const report = state.data;
        const page = el("div", "sx", renderHead(report), renderBar());

        const hasData = report.totals.plays > 0 || report.recent.length > 0;

        if (!hasData) {
            const empty = report.header.totalTracksPlayed > 0
                ? message("clock", "Aucune écoute sur cette période", "Choisis une période plus longue pour voir tes statistiques.")
                : message("headphones", "Aucune écoute enregistrée", "Écoute de la musique sur Spotify : les morceaux apparaîtront ici dès qu'ils seront terminés.");

            page.append(empty);
        } else {
            const views = { overview: renderOverview, rankings: renderRankings, habits: renderHabits, history: renderHistory };
            page.append(...(views[state.tab] || renderOverview)(report).filter(Boolean));
        }

        root.replaceChildren(page);
    }

    // ---------- Communication avec C# ----------

    function refresh() {
        if (!host) {
            state.error = "Les statistiques sont lues depuis la base locale de l'application Twichify Desktop.";
            render();
            return;
        }

        host.postMessage({ type: "stats.get", period: state.period, limit: state.limit });
    }

    if (host) {
        host.addEventListener("message", event => {
            const msg = event.data;
            if (!msg) return;

            if (msg.type === "stats") {
                const raw = JSON.stringify(msg.data);

                // Pas de redessin si rien n'a changé (actualisation automatique toutes les 30 s).
                if (raw === lastRaw && state.data) return;

                lastRaw = raw;
                state.error = null;
                state.data = msg.data;
                render();
            } else if (msg.type === "stats.error") {
                state.error = String(msg.data || "Erreur inconnue.");
                render();
            } else if (msg.type === "stats.reset") {
                state.data = null;
                state.limit = 20;
                lastRaw = "";
                render();
                refresh();
            }
        });
    }

    // Actualisation automatique toutes les 30 s tant que la page est affichée.
    function setActive(active) {
        clearInterval(timer);
        timer = null;

        if (active) {
            render();
            refresh();
            timer = setInterval(refresh, 30000);
        }
    }

    window.TwichifyStats = { setActive, refresh };
})();

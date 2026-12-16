const paths = new Map([
    ["/login.html", "login"],
    ["/inventory.html", "inventory"],
    ["/reservations.html", "reservations"],
    ["/manage-reservations.html", "manage"],
    ["/users.html", "users"]
]);
function menuFor(roles) {
    const links = new Map([["/inventory.html", "Inventorius"]]);
    if (roles.includes("Admin") || roles.includes("Manager")) {
        links.set("/manage-reservations.html", "Rezervacijos");
    } else if (roles.includes("User")) {
        links.set("/reservations.html", "Mano rezervacijos");
    }
    if (roles.includes("Admin")) links.set("/users.html", "Naudotojai");
    return links;
}

function renderMenu(main, links, current) {
    const nav = main.querySelector("nav");
    const logout = nav.querySelector("[data-logout]");
    nav.replaceChildren();
    for (const [path, title] of links) {
        const link = document.createElement("a");
        link.href = path;
        link.dataset.route = "";
        link.textContent = title;
        if (path === current) link.setAttribute("aria-current", "page");
        nav.append(link);
    }
    nav.append(logout);
}

const templates = new Map();
const initialScreen = document.querySelector("main[data-screen]");
templates.set(initialScreen.dataset.screen, { main: initialScreen.cloneNode(true), title: document.title });
const navigationMessage = document.getElementById("navigationMessage");
const accountChanges = typeof BroadcastChannel === "function" ? new BroadcastChannel("inventory-auth") : null;
let session = null;
let roles = [];
let navigation = 0;
let screenLifetime = new AbortController();

function loginFor(destination) {
    const url = new URL("/login.html", location.origin);
    const screen = paths.get(destination.pathname);
    if (screen && screen !== "login" && screen !== "inventory") url.searchParams.set("next", screen);
    const id = destination.searchParams.get("iranga");
    if (destination.pathname === "/inventory.html" && /^\d+$/.test(id)) url.searchParams.set("iranga", id);
    return url;
}

function afterLogin(loginUrl) {
    const next = loginUrl.searchParams.get("next");
    for (const [path, screen] of paths) {
        if (screen === next && screen !== "login") return new URL(path, location.origin);
    }
    const url = new URL("/inventory.html", location.origin);
    const id = loginUrl.searchParams.get("iranga");
    if (/^\d+$/.test(id)) url.searchParams.set("iranga", id);
    return url;
}

async function loadTemplate(url) {
    const screen = paths.get(url.pathname);
    if (!templates.has(screen)) {
        const response = await fetch(url.pathname, { headers: { Accept: "text/html" } });
        if (!response.ok) throw new Error("Nepavyko įkelti puslapio (HTTP " + response.status + ").");
        const page = new DOMParser().parseFromString(await response.text(), "text/html");
        const main = page.querySelector("main[data-screen]");
        if (main?.dataset.screen !== screen) throw new Error("Serveris grąžino kitą puslapį.");
        templates.set(screen, { main, title: page.title });
    }
    return templates.get(screen);
}

// Prisijungimo forma gali veikti ir tada, kai nepavyksta įkelti kito puslapio kodo.
async function loadView(path) {
    try {
        if (path === "/inventory.html") return (await import("./inventory.js?v=6")).showInventory;
        if (path === "/users.html") return (await import("./users.js?v=7")).showUsers;
        return (await import("./reservations.js?v=5")).showReservations;
    } catch (error) {
        console.error("Nepavyko įkelti puslapio modulio.", error);
        throw new Error("Nepavyko įkelti pasirinkto puslapio. Atnaujinkite jį klavišais „Ctrl + F5“.");
    }
}

async function go(input, mode = "push", notice = "") {
    const ticket = ++navigation;
    let url = new URL(input, location.origin);
    if (url.origin !== location.origin || !paths.has(url.pathname)) return;
    if (!session && url.pathname !== "/login.html") {
        url = loginFor(url);
        mode = "replace";
    } else if (session && url.pathname === "/login.html") {
        url = afterLogin(url);
        mode = "replace";
    }
    const links = menuFor(roles);
    if (session && !links.has(url.pathname)) {
        const fallback = links.has("/manage-reservations.html") ? "/manage-reservations.html" : "/reservations.html";
        url = new URL(links.has(fallback) ? fallback : "/inventory.html", location.origin);
        mode = "replace";
    }

    navigationMessage.textContent = "";
    try {
        const template = await loadTemplate(url);
        if (ticket !== navigation) return;
        if (mode === "replace") history.replaceState(null, "", url);
        else if (mode === "push" && location.href !== url.href) history.pushState(null, "", url);
        const main = document.importNode(template.main, true);
        screenLifetime.abort();
        screenLifetime = new AbortController();
        document.querySelector("main").replaceWith(main);
        main.hidden = false;
        document.title = template.title;
        main.querySelector("h1").focus({ preventScroll: true });
        window.scrollTo(0, 0);

        const message = main.querySelector("[data-message]");
        message.textContent = notice;
        if (url.pathname === "/login.html") {
            bindLogin(main, url);
            return;
        }
        const active = session;
        renderMenu(main, links, url.pathname);
        const logout = main.querySelector("[data-logout]");
        logout.addEventListener("click", async () => {
            if (logout.disabled) return;
            logout.disabled = true;
            try {
                const response = await active.logout();
                if (response.status === 401) {
                    if (active === session) endSession(loginFor(new URL(location.href)), "Paskyra pasikeitė. Atnaujinkite puslapį.");
                    return;
                }
                if (!response.ok) throw new Error("Atsijungti nepavyko (HTTP " + response.status + ").");
                accountChanges?.postMessage({ logout: active.sessionId });
                if (active === session) endSession(new URL("/login.html", location.origin), "Atsijungei.");
            } catch (error) {
                message.textContent = error.message || "Nepavyko susisiekti su serveriu.";
            } finally { logout.disabled = false; }
        });
        const show = await loadView(url.pathname);
        if (ticket !== navigation || active !== session) return;
        if (typeof show !== "function") throw new Error("Puslapio failai nesuderinti. Atnaujinkite puslapį klavišais „Ctrl + F5“.");
        if (url.pathname === "/inventory.html") await show(main, active, roles, url);
        else await show(main, active, screenLifetime.signal);
    } catch (error) {
        if (ticket === navigation) navigationMessage.textContent = error.message || "Nepavyko įkelti puslapio.";
    }
}

function endSession(url, notice) {
    screenLifetime.abort();
    session = null;
    roles = [];
    document.querySelector("main").replaceChildren();
    go(url, "replace", notice);
}

function startSession(result) {
    const active = createApiSession(result, () => {
        if (session === active) endSession(loginFor(new URL(location.href)), "Sesija baigėsi. Prisijunk iš naujo.");
    });
    session = active;
    roles = result.roles;
}

function bindLogin(main, url) {
    const form = main.querySelector("#loginForm");
    const button = form.querySelector("button");
    const message = main.querySelector("[data-message]");
    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (button.disabled) return;
        button.disabled = true;
        try {
            const fields = new FormData(form);
            const response = await sessionRequest("login-user", null, {
                userName: fields.get("userName"), password: fields.get("password")
            });
            if (!response.ok) {
                if (response.status === 401) message.textContent = "Prisijungti nepavyko. Patikrinkite duomenis arba pabandykite vėliau.";
                else if (response.status === 429) message.textContent = "Per daug bandymų. Netrukus bandyk dar kartą.";
                else message.textContent = "Prisijungti nepavyko (HTTP " + response.status + ").";
                return;
            }
            const result = await response.json();
            if (!main.isConnected) return;
            startSession(result);
            accountChanges?.postMessage({ login: session.sessionId });
            form.reset();
            await go(afterLogin(url), "replace");
        } catch (error) {
            message.textContent = error.message || "Nepavyko susisiekti su serveriu.";
        } finally { button.disabled = false; }
    });
}

document.addEventListener("click", event => {
    const link = event.target.closest("a[data-route]");
    if (!link || event.defaultPrevented || event.button !== 0 ||
        event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    go(link.href);
});
accountChanges?.addEventListener("message", ({ data }) => {
    if (!session) return;
    if (data?.logout === session.sessionId || (data?.login && data.login !== session.sessionId))
        endSession(loginFor(new URL(location.href)), "Sesija pasikeitė kitame skirtuke.");
});

async function start() {
    // Tik po patikros sprendžiame, ar reikia prisijungimo formos.
    let notice = "";
    navigationMessage.textContent = "Tikrinama sesija…";
    const waiting = setTimeout(() => {
        navigationMessage.textContent = "Sesijos patikra užtruko. Uždarykite kitus sistemos skirtukus ir atnaujinkite šį puslapį.";
    }, 5000);
    try {
        const response = await sessionRequest("refresh-token", "restore");
        if (response.status === 200) startSession(await response.json());
        else if (response.status === 401) notice = "Sesija baigėsi. Prisijunk iš naujo.";
        else if (response.status !== 204) {
            navigationMessage.textContent = response.status === 429
                ? "Per daug užklausų. Po minutės atnaujinkite puslapį."
                : "Nepavyko patikrinti sesijos (HTTP " + response.status + "). Atnaujinkite puslapį.";
            return;
        }
    } catch (error) {
        console.error("Sesijos patikra nepavyko.", error);
        navigationMessage.textContent = typeof sessionRequest !== "function"
            ? "Nepavyko įkelti naujos „api-session.js“ versijos. Atnaujinkite puslapį klavišais „Ctrl + F5“."
            : "Nepavyko patikrinti sesijos. Patikrinkite ryšį ir atnaujinkite puslapį.";
        return;
    } finally {
        clearTimeout(waiting);
    }
    window.addEventListener("popstate", () => go(location.href, "pop"));
    await go(location.href, "replace", notice);
}

// Grįžus iš naršyklės puslapių podėlio, iš naujo patikriname slapuką.
window.addEventListener("pageshow", event => { if (event.persisted) location.reload(); });
start();

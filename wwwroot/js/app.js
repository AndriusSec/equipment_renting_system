import { showUsers } from "./users.js?v=7";
import { showInventory } from "./inventory.js?v=5";
import { showReservations } from "./reservations.js?v=5";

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
                if (!response.ok) throw new Error("Atsijungti nepavyko (HTTP " + response.status + ").");
                if (active === session) endSession(new URL("/login.html", location.origin), "Atsijungei.");
            } catch (error) {
                message.textContent = error.message || "Nepavyko susisiekti su serveriu.";
            } finally { logout.disabled = false; }
        });
        if (url.pathname === "/inventory.html") await showInventory(main, active, roles, url);
        else if (url.pathname === "/users.html") await showUsers(main, active, screenLifetime.signal);
        else await showReservations(main, active, screenLifetime.signal);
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
            const response = await fetch("/api/authentication/login-user", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ userName: fields.get("userName"), password: fields.get("password") })
            });
            if (!response.ok) {
                if (response.status === 401) message.textContent = "Prisijungti nepavyko. Patikrinkite duomenis arba pabandykite vėliau.";
                else if (response.status === 429) message.textContent = "Per daug bandymų. Netrukus bandyk dar kartą.";
                else message.textContent = "Prisijungti nepavyko (HTTP " + response.status + ").";
                return;
            }
            const result = await response.json();
            if (!main.isConnected) return;
            const active = createApiSession(result, () => {
                if (session === active) endSession(loginFor(new URL(location.href)), "Sesija baigėsi. Prisijunk iš naujo.");
            });
            session = active;
            roles = Array.isArray(result.roles) ? result.roles : [];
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
window.addEventListener("popstate", () => go(location.href, "pop"));
go(location.href, "replace");

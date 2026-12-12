import { showInventory } from "./inventory.js";
import { showReservations } from "./reservations.js?v=2";

const paths = new Map([
    ["/login.html", "login"],
    ["/inventory.html", "inventory"],
    ["/reservations.html", "reservations"],
    ["/manage-reservations.html", "manage"]
]);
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
    if (destination.pathname === "/reservations.html") url.searchParams.set("next", "reservations");
    if (destination.pathname === "/manage-reservations.html") url.searchParams.set("next", "manage");
    const id = destination.searchParams.get("iranga");
    if (destination.pathname === "/inventory.html" && /^\d+$/.test(id)) url.searchParams.set("iranga", id);
    return url;
}

function afterLogin(loginUrl) {
    if (loginUrl.searchParams.get("next") === "manage")
        return new URL("/manage-reservations.html", location.origin);
    if (loginUrl.searchParams.get("next") === "reservations")
        return new URL("/reservations.html", location.origin);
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
    const manager = roles.includes("Manager");
    if (url.pathname === "/manage-reservations.html" && !manager) {
        url = new URL("/reservations.html", location.origin);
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
        const logout = main.querySelector("[data-logout]");
        if (manager) {
            const link = document.createElement("a");
            link.dataset.route = "";
            link.href = "/manage-reservations.html";
            link.textContent = "Rezervacijos";
            if (url.pathname === link.pathname) link.setAttribute("aria-current", "page");
            logout.before(link);
        }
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
                if (response.status === 401) message.textContent = "Neteisingas naudotojo vardas arba slaptažodis.";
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

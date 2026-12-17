import { createApiSession, sessionRequest } from "../api-session.js?v=3";

// Kairėje – adresas, dešinėje – atitinkamo HTML elemento <main> atributas data-screen.
const pages = {
    "/login.html": "login",
    "/inventory.html": "inventory",
    "/reservations.html": "reservations",
    "/manage-reservations.html": "manage",
    "/users.html": "users"
};

const navigationMessage = document.getElementById("navigationMessage");
const templates = {};
const firstPage = document.querySelector("main[data-screen]");
templates[firstPage.dataset.screen] = { main: firstPage.cloneNode(true), title: document.title };

let session = null;
let roles = [];
let navigation = 0;
let screenLifetime = new AbortController();
let accountChanges = null;

if (typeof BroadcastChannel === "function") {
    accountChanges = new BroadcastChannel("inventory-auth");
    accountChanges.addEventListener("message", accountChanged);
}

window.addEventListener("pageshow", checkCachedPage);
start();

// Po F5 pirmiausia tikriname, ar naršyklėje liko galiojantis sesijos slapukas.
async function start() {
    let notice = "";
    navigationMessage.textContent = "Tikrinama sesija…";
    const timer = setTimeout(showDelay, 5000);
    try {
        const response = await sessionRequest("refresh-token", "restore");
        if (response.status === 200) {
            startSession(await response.json());
        } else if (response.status === 401) {
            notice = "Sesija baigėsi. Prisijunk iš naujo.";
        } else if (response.status === 429) {
            navigationMessage.textContent = "Per daug užklausų. Po minutės atnaujinkite puslapį.";
            return;
        } else if (response.status !== 204) {
            navigationMessage.textContent = "Nepavyko patikrinti sesijos (HTTP " + response.status + "). Atnaujinkite puslapį.";
            return;
        }
    } catch (error) {
        console.error("Sesijos patikra nepavyko.", error);
        navigationMessage.textContent = "Nepavyko patikrinti sesijos. Patikrinkite ryšį ir atnaujinkite puslapį.";
        return;
    } finally {
        clearTimeout(timer);
    }

    document.addEventListener("click", followLink);
    window.addEventListener("popstate", showPreviousPage);
    await go(location.href, "replace", notice);
}

function showDelay() {
    navigationMessage.textContent = "Sesijos patikra užtruko. Uždarykite kitus sistemos skirtukus ir atnaujinkite šį puslapį.";
}

function checkCachedPage(event) {
    if (event.persisted) location.reload();
}

// Prisijungimas ir atsijungimas
function startSession(result) {
    function expired() {
        if (session === active) endSession("Sesija baigėsi. Prisijunk iš naujo.");
    }
    const active = createApiSession(result, expired);
    session = active;
    roles = result.roles;
}

function endSession(notice, rememberPage = true) {
    session = null;
    roles = [];
    screenLifetime.abort();
    document.querySelector("main").replaceChildren();

    let destination = "/login.html";
    if (rememberPage) destination = loginFor(new URL(location.href));
    go(destination, "replace", notice);
}

function accountChanged(event) {
    const data = event.data;
    if (!session || !data) return;
    const loggedOut = data.logout === session.sessionId;
    const differentLogin = data.login && data.login !== session.sessionId;
    if (loggedOut || differentLogin) endSession("Sesija pasikeitė kitame skirtuke.");
}

function loginError(status) {
    if (status === 401) return "Prisijungti nepavyko. Patikrinkite duomenis arba pabandykite vėliau.";
    if (status === 429) return "Per daug bandymų. Netrukus bandyk dar kartą.";
    return "Prisijungti nepavyko (HTTP " + status + ").";
}

async function login(event) {
    event.preventDefault();
    const form = event.currentTarget;
    const button = form.querySelector("button");
    const message = form.closest("main").querySelector("[data-message]");
    if (button.disabled) return;

    button.disabled = true;
    try {
        const fields = new FormData(form);
        const credentials = {
            userName: fields.get("userName"),
            password: fields.get("password")
        };
        const response = await sessionRequest("login-user", null, credentials);
        if (!response.ok) {
            message.textContent = loginError(response.status);
            return;
        }
        const result = await response.json();
        if (!form.isConnected) return;
        startSession(result);
        if (accountChanges) accountChanges.postMessage({ login: session.sessionId });
        form.reset();
        await go(afterLogin(new URL(location.href)), "replace");
    } catch (error) {
        message.textContent = error.message || "Nepavyko susisiekti su serveriu.";
    } finally {
        button.disabled = false;
    }
}

async function logout(event) {
    const button = event.currentTarget;
    const message = button.closest("main").querySelector("[data-message]");
    const active = session;
    if (button.disabled || !active) return;

    button.disabled = true;
    try {
        const response = await active.logout();
        if (response.status === 401) {
            if (session === active) endSession("Paskyra pasikeitė. Atnaujinkite puslapį.");
            return;
        }
        if (!response.ok) throw new Error("Atsijungti nepavyko (HTTP " + response.status + ").");
        if (accountChanges) accountChanges.postMessage({ logout: active.sessionId });
        if (session === active) endSession("Atsijungei.", false);
    } catch (error) {
        message.textContent = error.message || "Nepavyko susisiekti su serveriu.";
    } finally {
        button.disabled = false;
    }
}

// Nukreipimas po prisijungimo. Iš QR nuorodos išsaugome tik skaitinį įrangos ID.
function copyEquipmentId(from, to) {
    const id = from.searchParams.get("iranga");
    if (/^\d+$/.test(id)) to.searchParams.set("iranga", id);
}

function loginFor(destination) {
    const url = new URL("/login.html", location.origin);
    const screen = pages[destination.pathname];
    if (screen === "inventory") copyEquipmentId(destination, url);
    else if (screen && screen !== "login") url.searchParams.set("next", screen);
    return url;
}

function afterLogin(loginUrl) {
    const next = loginUrl.searchParams.get("next");
    for (const path of Object.keys(pages)) {
        if (pages[path] === next && next !== "login") return new URL(path, location.origin);
    }
    const url = new URL("/inventory.html", location.origin);
    copyEquipmentId(loginUrl, url);
    return url;
}

function menuForUser() {
    // Čia parenkame tik meniu nuorodas. Teises atlikti veiksmus tikrina API.
    const links = { "/inventory.html": "Inventorius" };
    if (roles.includes("Admin") || roles.includes("Manager")) {
        links["/manage-reservations.html"] = "Rezervacijos";
    } else if (roles.includes("User")) {
        links["/reservations.html"] = "Mano rezervacijos";
    }
    if (roles.includes("Admin")) links["/users.html"] = "Naudotojai";
    return links;
}

function allowedPage(url, links) {
    if (!session) {
        if (url.pathname === "/login.html") return url;
        return loginFor(url);
    }
    if (url.pathname === "/login.html") url = afterLogin(url);
    if (links[url.pathname]) return url;

    if (links["/manage-reservations.html"]) return new URL("/manage-reservations.html", location.origin);
    if (links["/reservations.html"]) return new URL("/reservations.html", location.origin);
    return new URL("/inventory.html", location.origin);
}

function renderMenu(main, links, current) {
    const nav = main.querySelector("nav");
    const button = nav.querySelector("[data-logout]");
    nav.replaceChildren();
    for (const path of Object.keys(links)) {
        const link = document.createElement("a");
        link.href = path;
        link.dataset.route = "";
        link.textContent = links[path];
        if (path === current) link.setAttribute("aria-current", "page");
        nav.append(link);
    }
    button.addEventListener("click", logout);
    nav.append(button);
}

// Naršymas tarp puslapių. Keičiame tik <main>, kad neprarastume sesijos.
function followLink(event) {
    const link = event.target.closest("a[data-route]");
    if (!link || event.defaultPrevented || event.button !== 0) return;
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    go(link.href);
}

function showPreviousPage() {
    go(location.href, "pop");
}

async function loadTemplate(path) {
    const screen = pages[path];
    if (templates[screen]) return templates[screen];

    const response = await fetch(path, { headers: { Accept: "text/html" } });
    if (!response.ok) throw new Error("Nepavyko įkelti puslapio (HTTP " + response.status + ").");
    const html = await response.text();
    const page = new DOMParser().parseFromString(html, "text/html");
    const main = page.querySelector("main[data-screen]");
    if (!main || main.dataset.screen !== screen) throw new Error("Serveris grąžino kitą puslapį.");

    templates[screen] = { main: main, title: page.title };
    return templates[screen];
}

function replacePage(template) {
    // Išėjus iš puslapio reikia sustabdyti jo laikmačius ir įvykių stebėjimą.
    screenLifetime.abort();
    screenLifetime = new AbortController();
    const main = document.importNode(template.main, true);
    document.querySelector("main").replaceWith(main);
    main.hidden = false;
    document.title = template.title;
    main.querySelector("h1").focus({ preventScroll: true });
    window.scrollTo(0, 0);
    return main;
}

// Puslapio kodą įkeliame tik tada, kai jo reikia.
async function loadView(screen) {
    try {
        if (screen === "inventory") return await import("./inventory.js?v=7");
        if (screen === "users") return await import("./users.js?v=8");
        return await import("./reservations.js?v=6");
    } catch (error) {
        console.error("Nepavyko įkelti puslapio modulio.", error);
        throw new Error("Nepavyko įkelti pasirinkto puslapio. Atnaujinkite jį klavišais „Ctrl + F5“.");
    }
}

async function go(input, mode = "push", notice = "") {
    const requested = new URL(input, location.origin);
    if (requested.origin !== location.origin || !pages[requested.pathname]) return;

    const links = menuForUser();
    const url = allowedPage(requested, links);
    if (requested.href !== url.href) mode = "replace";

    navigation++;
    const pageNumber = navigation;
    navigationMessage.textContent = "";
    try {
        const template = await loadTemplate(url.pathname);
        // Jei jau pasirinktas kitas puslapis, ankstesnis atsakymas nebereikalingas.
        if (pageNumber !== navigation) return;
        if (mode === "replace") history.replaceState(null, "", url);
        if (mode === "push" && location.href !== url.href) history.pushState(null, "", url);

        const main = replacePage(template);
        main.querySelector("[data-message]").textContent = notice;
        const screen = main.dataset.screen;
        if (screen === "login") {
            main.querySelector("#loginForm").addEventListener("submit", login);
            return;
        }

        renderMenu(main, links, url.pathname);
        const view = await loadView(screen);
        if (pageNumber !== navigation) return;
        if (screen === "inventory") await view.showInventory(main, session, roles, url);
        else if (screen === "users") await view.showUsers(main, session, screenLifetime.signal);
        else await view.showReservations(main, session, screenLifetime.signal);
    } catch (error) {
        if (pageNumber === navigation) navigationMessage.textContent = error.message || "Nepavyko įkelti puslapio.";
    }
}

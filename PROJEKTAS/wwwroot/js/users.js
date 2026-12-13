import { requireSuccess } from "./api-response.js";

const roles = new Map([["User", "Klientas"], ["Manager", "Vadybininkas"], ["Admin", "Administratorius"]]);
const localTime = new Intl.DateTimeFormat("lt-LT", { dateStyle: "medium", timeStyle: "short" });

function element(tag, text, style) {
    const node = document.createElement(tag);
    node.textContent = text;
    if (style) node.className = style;
    return node;
}

function accountRow(account, change) {
    const row = document.createElement("li");
    const name = element("h2", account.userName);
    const status = account.lockedUntil ? "Užrakinta iki " + localTime.format(new Date(account.lockedUntil))
        : account.locked ? "Užblokuota" : "Aktyvi";
    row.append(name, element("strong", status, "reservation-state " + (account.locked ? "rejected" : "approved")));
    if (account.isSelf) {
        row.append(element("p", "Jūsų paskyra · " + account.roles.join(", ")));
        return row;
    }

    const actions = document.createElement("div");
    actions.className = "reservation-actions";
    const select = document.createElement("select");
    select.setAttribute("aria-label", "Paskyros „" + account.userName + "“ rolė");
    const current = account.roles.length === 1 ? account.roles[0] : "";
    if (!current) select.add(new Option(account.roles.join(", ") || "Pasirinkite rolę", ""));
    for (const [value, label] of roles) select.add(new Option(label + " (" + value + ")", value));
    select.value = current;

    const save = element("button", "Keisti rolę");
    save.type = "button";
    save.disabled = true;
    select.addEventListener("change", () => {
        save.disabled = !select.value || select.value === current;
    });
    save.addEventListener("click", () => {
        const role = select.value;
        if (role && role !== current && window.confirm("Paskyrai „" + account.userName +
            "“ palikti tik rolę „" + role + "“? Reikės prisijungti iš naujo."))
            change(account, { role });
    });

    const lock = element("button", account.locked ? "Atblokuoti" : "Užblokuoti",
        account.locked ? "reservation-approve" : "reservation-reject");
    lock.type = "button";
    lock.addEventListener("click", () => {
        if (window.confirm(lock.textContent + " paskyrą „" + account.userName + "“?"))
            change(account, { locked: !account.locked });
    });
    actions.append(select, save, lock);
    row.append(actions);
    return row;
}

function eventRow(event) {
    const row = document.createElement("li");
    const stamp = element("time", localTime.format(new Date(event.createdAtUtc)));
    stamp.dateTime = event.createdAtUtc;
    row.append(stamp, " · ", element("strong", event.actorName), " · ", element("span", event.action + " · " + event.target));
    return row;
}

export async function showUsers(main, session, signal) {
    const accounts = main.querySelector("#accounts");
    const events = main.querySelector("#events");
    const audit = main.querySelector("#audit");
    const message = main.querySelector("[data-message]");
    const reload = main.querySelector("#refreshAccounts");
    let busy = false;

    async function load(account, update) {
        if (busy || signal.aborted) return;
        busy = true;
        reload.disabled = true;
        accounts.inert = true;
        let notice = "";
        try {
            if (account) {
                const response = await session.send("/api/admin/users/" + encodeURIComponent(account.id), {
                    method: "PATCH",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({ version: account.version, ...update })
                });
                if (response.status === 409 || response.status === 404) {
                    const error = await response.json().catch(() => null);
                    notice = error?.message || "Paskyros duomenys pasikeitė.";
                } else {
                    await requireSuccess(response);
                    notice = "Paskyra „" + account.userName + "“ atnaujinta.";
                }
            }
            if (signal.aborted) return;
            const response = await session.send("/api/admin/users", { cache: "no-store" });
            await requireSuccess(response);
            const users = await response.json();
            if (signal.aborted) return;
            accounts.replaceChildren(...users.map(user => accountRow(user, load)));
            message.textContent = notice;
            await loadEvents();
        } catch (error) {
            if (signal.aborted) return;
            message.textContent = [notice, error.message, "Atnaujinkite sąrašą."].filter(Boolean).join(" ");
            accounts.replaceChildren();
            events.replaceChildren();
            audit.hidden = true;
        } finally {
            accounts.inert = false;
            reload.disabled = false;
            busy = false;
        }
    }

    async function loadEvents() {
        events.replaceChildren();
        audit.hidden = true;
        try {
            const log = await session.send("/api/admin/events", { cache: "no-store" });
            if (signal.aborted || log.status === 204) return;
            await requireSuccess(log);
            const entries = log.status === 204 ? [] : await log.json();
            if (signal.aborted) return;
            audit.hidden = false;
            events.replaceChildren(...entries.map(eventRow));
            if (!entries.length) events.append(element("li", "Veiksmų dar nėra."));
        } catch (error) {
            if (signal.aborted) return;
            audit.hidden = false;
            events.append(element("li", error.message || "Nepavyko gauti veiksmų istorijos."));
        }
    }

    reload.addEventListener("click", () => load());
    message.textContent = "Įkeliamos paskyros…";
    await load();
}

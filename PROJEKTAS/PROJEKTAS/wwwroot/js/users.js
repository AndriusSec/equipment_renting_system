import { getJson, readError, requireSuccess, sendJson } from "./api-response.js?v=2";

const usersPath = "/api/admin/users";
const localTime = new Intl.DateTimeFormat("lt-LT", { dateStyle: "medium", timeStyle: "short" });

export async function showUsers(main, session, signal) {
    const accounts = main.querySelector("#accounts");
    const template = main.querySelector("#accountTemplate");
    const events = main.querySelector("#events");
    const audit = main.querySelector("#audit");
    const message = main.querySelector("[data-message]");
    const reload = main.querySelector("#refreshAccounts");

    reload.addEventListener("click", function () {
        loadAccounts();
    });
    message.textContent = "Įkeliamos paskyros…";
    await loadAccounts();

    // Po sėkmingo pakeitimo ir po konflikto sąrašą iš naujo gauname iš serverio.
    async function loadAccounts(account, changes) {
        if (reload.disabled || signal.aborted) return;
        reload.disabled = true;
        accounts.inert = true;
        let notice = "";
        try {
            if (account) notice = await updateAccount(session, account, changes);
            if (signal.aborted) return;

            const users = await getJson(session, usersPath);
            if (signal.aborted) return;
            accounts.replaceChildren();
            for (const user of users) {
                accounts.append(accountRow(template, user, loadAccounts));
            }
            message.textContent = notice;
            await loadEvents();
        } catch (error) {
            if (signal.aborted) return;
            message.textContent = (notice + " " + error.message + " Atnaujinkite sąrašą.").trim();
            accounts.replaceChildren();
            events.replaceChildren();
            audit.hidden = true;
        } finally {
            accounts.inert = false;
            reload.disabled = false;
        }
    }

    async function loadEvents() {
        audit.hidden = true;
        events.replaceChildren();
        try {
            const response = await session.send("/api/admin/events", { cache: "no-store" });
            if (signal.aborted || response.status === 204) return;
            await requireSuccess(response);
            const entries = await response.json();
            if (signal.aborted) return;
            audit.hidden = false;
            if (entries.length === 0) events.append(element("li", "Veiksmų dar nėra."));
            for (const entry of entries) events.append(eventRow(entry));
        } catch (error) {
            if (signal.aborted) return;
            audit.hidden = false;
            events.append(element("li", error.message || "Nepavyko gauti veiksmų istorijos."));
        }
    }
}

async function updateAccount(session, account, changes) {
    const path = usersPath + "/" + encodeURIComponent(account.id);
    // Versija leidžia serveriui aptikti kito administratoriaus pakeitimus.
    changes.version = account.version;
    const response = await sendJson(session, "PATCH", path, changes);
    if (response.status === 409 || response.status === 404) {
        return readError(response, "Paskyros duomenys pasikeitė.");
    }
    await requireSuccess(response);
    return "Paskyra „" + account.userName + "“ atnaujinta.";
}

function accountRow(template, account, saveChanges) {
    const row = template.content.firstElementChild.cloneNode(true);
    row.querySelector("h2").textContent = account.userName;
    const status = row.querySelector("strong");
    status.textContent = accountStatus(account);
    if (account.locked) status.classList.add("rejected");
    else status.classList.add("approved");

    // Administratorius negali keisti savo paties teisių.
    if (account.isSelf) {
        row.querySelector(".reservation-actions").remove();
        row.append(element("p", "Jūsų paskyra · " + account.roles.join(", ")));
        return row;
    }
    prepareRole(row, account, saveChanges);
    prepareLock(row, account, saveChanges);
    return row;
}

function accountStatus(account) {
    if (account.lockedUntil) return "Užrakinta iki " + localTime.format(new Date(account.lockedUntil));
    if (account.locked) return "Užblokuota";
    return "Aktyvi";
}

function prepareRole(row, account, saveChanges) {
    const select = row.querySelector("select");
    const save = row.querySelector("[data-save]");
    select.setAttribute("aria-label", "Paskyros „" + account.userName + "“ rolė");

    let current = "";
    if (account.roles.length === 1) {
        current = account.roles[0];
    } else {
        const label = account.roles.join(", ") || "Pasirinkite rolę";
        select.add(new Option(label, ""), 0);
    }
    select.value = current;

    select.onchange = function () {
        save.disabled = !select.value || select.value === current;
    };
    save.onclick = function () {
        const role = select.value;
        if (!role || role === current) return;
        const question = "Paskyrai „" + account.userName + "“ palikti tik rolę „" + role + "“? Reikės prisijungti iš naujo.";
        if (window.confirm(question)) saveChanges(account, { role: role });
    };
}

function prepareLock(row, account, saveChanges) {
    const button = row.querySelector("[data-lock]");
    if (account.locked) {
        button.textContent = "Atblokuoti";
        button.className = "reservation-approve";
    } else {
        button.textContent = "Užblokuoti";
        button.className = "reservation-reject";
    }
    button.onclick = function () {
        const question = button.textContent + " paskyrą „" + account.userName + "“?";
        if (window.confirm(question)) saveChanges(account, { locked: !account.locked });
    };
}

function element(tag, text) {
    const node = document.createElement(tag);
    node.textContent = text;
    return node;
}

function eventRow(entry) {
    const row = document.createElement("li");
    const time = element("time", localTime.format(new Date(entry.createdAtUtc)));
    time.dateTime = entry.createdAtUtc;
    const actor = element("strong", entry.actorName);
    const action = element("span", entry.action + " · " + entry.target);
    row.append(time, " · ", actor, " · ", action);
    return row;
}

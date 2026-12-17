import { readError, requireSuccess } from "./api-response.js?v=2";

const localTime = new Intl.DateTimeFormat("lt-LT", { dateStyle: "medium", timeStyle: "short" });
const stateLabels = {
    pending: "Laukiama patvirtinimo",
    approved: "Patvirtinta",
    rejected: "Atmesta",
    cancelled: "Atšaukta",
    ended: "Pasibaigusi"
};

export async function showReservations(main, session, signal) {
    const manager = main.dataset.screen === "manage";
    const list = main.querySelector("ul.items");
    const message = main.querySelector("[data-message]");
    const refresh = main.querySelector("#refreshReservations");
    const filter = main.querySelector("#reservationFilter");
    const empty = main.querySelector("#noReservations");
    let path = "/api/reservations/mine";
    let records = [];
    let timer;

    refresh.addEventListener("click", function () {
        load();
    });
    if (manager) {
        path = "/api/reservations/all";
        filter.addEventListener("change", render);
    } else {
        document.addEventListener("visibilitychange", onVisibilityChange, { signal: signal });
        signal.addEventListener("abort", stopTimer);
    }

    message.textContent = "Įkeliamos rezervacijos…";
    await load();

    // signal.aborted reiškia, kad naudotojas jau perėjo į kitą puslapį.
    // Jei naudotojas pasirinko veiksmą, pirmiausia pakeičiame rezervaciją.
    // Tada gauname naujausią sąrašą iš API.
    async function load(action, record) {
        if (refresh.disabled || signal.aborted) return;
        refresh.disabled = true;
        if (manager) filter.disabled = true;
        let notice = "";
        try {
            if (action) notice = await changeReservation(session, action, record);
            if (signal.aborted) return;

            const response = await session.send(path, { cache: "no-store" });
            if (signal.aborted) return;
            if (response.status === 403) clearList();
            await requireSuccess(response);
            const next = await response.json();
            if (signal.aborted) return;

            if (!manager && !action) notice = decisionNotice(records, next);
            records = next;
            render();
            if (!manager && records.length === 0 && !notice) notice = "Kol kas rezervacijų nėra.";
            message.textContent = notice;
        } catch (error) {
            if (signal.aborted) return;
            if (notice) {
                clearList();
                message.textContent = notice + " Sąrašo įkelti nepavyko. Paspauskite „Atnaujinti sąrašą“.";
            } else {
                message.textContent = error.message;
            }
        } finally {
            refresh.disabled = false;
            if (manager) filter.disabled = false;
            scheduleRefresh();
        }
    }

    function clearList() {
        records = [];
        list.replaceChildren();
    }

    function render() {
        const now = Date.now();
        let visible = records;
        if (manager) {
            visible = managerRecords(records, filter.value, now);
            empty.hidden = visible.length > 0;
            empty.textContent = "Pasirinktos būsenos rezervacijų nėra.";
            if (records.length === 0) empty.textContent = "Kol kas rezervacijų nėra.";
        }
        list.replaceChildren();
        for (const record of visible) {
            const state = stateOf(record, now);
            const row = reservationRow(record, state, manager, now);
            addActions(row, record, state);
            list.append(row);
        }
    }

    function addActions(row, record, state) {
        if (!manager) {
            if (record.equipmentId != null && (state === "pending" || state === "approved")) {
                row.append(actionButton("Atšaukti", "cancel", record));
            }
            return;
        }

        if (state !== "pending") return;
        if (record.isMine) {
            row.append(element("p", "Jūsų prašymą gali įvertinti kitas vadovas arba administratorius."));
            return;
        }
        if (record.equipmentId == null) return;

        const actions = document.createElement("div");
        actions.className = "reservation-actions";
        actions.append(actionButton("Patvirtinti", "approve", record));
        actions.append(actionButton("Atmesti", "reject", record));
        row.append(actions);
    }

    function actionButton(text, action, record) {
        const button = element("button", text);
        button.type = "button";
        button.className = "reservation-" + action;
        button.onclick = function () {
            if (refresh.disabled) return;
            let subject = equipmentName(record);
            if (manager) subject = record.userName + " – " + subject;
            const question = text + " rezervaciją?\n" + subject + "\n" + periodText(record);
            if (window.confirm(question)) load(action, record);
        };
        return button;
    }

    // Tikriname kas 30 sekundžių, kol klientas laukia bent vieno sprendimo.
    function stopTimer() {
        clearTimeout(timer);
        timer = null;
    }

    function scheduleRefresh() {
        stopTimer();
        if (manager || signal.aborted) return;
        for (const record of records) {
            if (stateOf(record, Date.now()) === "pending") {
                timer = setTimeout(onVisibilityChange, 30000);
                return;
            }
        }
    }

    function onVisibilityChange() {
        if (!document.hidden && timer) load();
    }
}

async function changeReservation(session, action, record) {
    let response;
    if (action === "cancel") {
        const path = "/api/equipment/" + record.equipmentId + "/reservations/" + record.id;
        response = await session.send(path, { method: "DELETE" });
    } else {
        const path = "/api/reservations/" + record.id + "/" + action;
        response = await session.send(path, { method: "POST" });
    }

    if (response.status === 404 || response.status === 409) {
        return readError(response, "Rezervacijos būsena pasikeitė.");
    }
    await requireSuccess(response);
    if (action === "cancel") return "Rezervacija atšaukta.";
    if (action === "approve") return "Rezervacija patvirtinta.";
    return "Rezervacija atmesta.";
}

// Būsenos ir filtravimas
function stateOf(record, now) {
    if (record.cancelledAtUtc) return "cancelled";
    if (record.decision === "Rejected") return "rejected";
    if (Date.parse(record.endsAtUtc) <= now) return "ended";
    if (record.decision === "Pending") return "pending";
    return "approved";
}

function stateText(record, state, manager) {
    if (state === "ended" && record.decision === "Pending") return "Laikas praėjo be patvirtinimo";
    if (!manager && state === "rejected") return "Jūsų rezervacija atmesta.";
    if (!manager && state === "approved") return "Jūsų rezervacija patvirtinta.";
    return stateLabels[state];
}

function managerRecords(records, selected, now) {
    const pending = [];
    const history = [];
    for (const record of records) {
        const state = stateOf(record, now);
        if (selected !== "all" && state !== selected) continue;
        if (state === "pending") pending.push(record);
        else history.push(record);
    }

    // Prašymai rodomi nuo artimiausio. Istorijai paliekame API grąžintą tvarką.
    pending.sort(compareStart);
    return pending.concat(history);
}

function compareStart(first, second) {
    return Date.parse(first.startsAtUtc) - Date.parse(second.startsAtUtc);
}

function decisionNotice(previous, next) {
    const waiting = new Set();
    for (const record of previous) {
        if (record.decision === "Pending" && !record.cancelledAtUtc) waiting.add(record.id);
    }

    let notice = "";
    for (const record of next) {
        if (!waiting.has(record.id) || record.cancelledAtUtc || record.decision === "Pending") continue;
        if (notice) return "Atnaujintos jūsų rezervacijos. Sprendimus rasite prie įrankių.";
        let result = "Jūsų rezervacija atmesta.";
        if (record.decision === "Approved") result = "Jūsų rezervacija patvirtinta.";
        notice = equipmentName(record) + " · " + result;
    }
    return notice;
}

// Vienos rezervacijos atvaizdavimas
function element(tag, text) {
    const node = document.createElement(tag);
    node.textContent = text;
    return node;
}

function equipmentName(record) {
    return record.equipmentName + " (" + record.inventoryNumber + ")";
}

function equipmentTitle(record) {
    const name = equipmentName(record);
    if (record.equipmentId == null) return element("h2", name);

    const title = document.createElement("h2");
    const link = element("a", name);
    link.dataset.route = "";
    link.href = "/inventory.html?iranga=" + encodeURIComponent(record.equipmentId);
    title.append(link);
    return title;
}

function periodText(record) {
    const start = localTime.format(new Date(record.startsAtUtc));
    const end = localTime.format(new Date(record.endsAtUtc));
    return start + " – " + end;
}

function timeNote(label, value) {
    const time = element("time", localTime.format(new Date(value)));
    time.dateTime = value;
    const note = element("p", label + " · ");
    note.className = "reservation-note";
    note.append(time);
    return note;
}

function reservationRow(record, state, manager, now) {
    const row = document.createElement("li");
    const badge = element("strong", stateText(record, state, manager));
    badge.className = "reservation-state " + state;
    row.append(equipmentTitle(record), badge);
    if (manager) row.append(element("p", "Naudotojas · " + record.userName));

    const period = element("p", periodText(record));
    if (state === "approved") {
        if (Date.parse(record.startsAtUtc) <= now) period.append(" · Vykstanti");
        else period.append(" · Būsima");
    }
    row.append(period);
    if (record.cancelledAtUtc) {
        row.append(timeNote("Atšaukimo laikas", record.cancelledAtUtc));
    } else if (record.decidedAtUtc) {
        let label = "Sprendimo laikas";
        if (state === "ended") label = "Patvirtinta";
        row.append(timeNote(label, record.decidedAtUtc));
    }
    return row;
}

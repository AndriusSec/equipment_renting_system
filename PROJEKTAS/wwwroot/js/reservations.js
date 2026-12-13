import { requireSuccess } from "./api-response.js";

const localTime = new Intl.DateTimeFormat("lt-LT", { dateStyle: "medium", timeStyle: "short" });
const stateLabels = {
    pending: "Laukiama patvirtinimo",
    approved: "Patvirtinta",
    rejected: "Atmesta",
    cancelled: "Atšaukta",
    ended: "Pasibaigusi"
};

function stateOf(record, now) {
    if (record.cancelledAtUtc) return "cancelled";
    if (record.decision === "Rejected") return "rejected";
    if (Date.parse(record.endsAtUtc) <= now) return "ended";
    return record.decision === "Pending" ? "pending" : "approved";
}

function stateText(record, state, manager) {
    if (state === "ended" && record.decision === "Pending") return "Laikas praėjo be patvirtinimo";
    if (state === "rejected" && !manager) return "Jūsų rezervacija atmesta.";
    if (state === "approved" && !manager) return "Jūsų rezervacija patvirtinta.";
    return stateLabels[state];
}

function periodText(record) {
    return localTime.format(new Date(record.startsAtUtc)) + " – " + localTime.format(new Date(record.endsAtUtc));
}

function decisionNotice(previous, next) {
    const waiting = new Set(previous.filter(r => r.decision === "Pending" && !r.cancelledAtUtc).map(r => r.id));
    const updates = next.filter(r => waiting.has(r.id) && !r.cancelledAtUtc && r.decision !== "Pending");
    if (!updates.length) return "";
    if (updates.length > 1) return "Atnaujintos jūsų rezervacijos. Sprendimus rasite prie įrankių.";
    const item = updates[0];
    const result = item.decision === "Approved" ? "Jūsų rezervacija patvirtinta." : "Jūsų rezervacija atmesta.";
    return item.equipmentName + " (" + item.inventoryNumber + ") · " + result;
}

function equipmentTitle(record, name) {
    const title = document.createElement("h2");
    if (record.equipmentId == null) {
        title.textContent = name;
    } else {
        const link = document.createElement("a");
        link.dataset.route = "";
        link.href = "/inventory.html?iranga=" + encodeURIComponent(record.equipmentId);
        link.textContent = name;
        title.append(link);
    }
    return title;
}

function timeNote(label, value) {
    const stamp = document.createElement("time");
    stamp.dateTime = value;
    stamp.textContent = localTime.format(new Date(value));
    const note = document.createElement("p");
    note.className = "reservation-note";
    note.append(label + " · ", stamp);
    return note;
}

export async function showReservations(main, session, signal) {
    const manager = main.dataset.screen === "manage";
    const list = main.querySelector(manager ? "#allReservations" : "#myReservations");
    const message = main.querySelector("[data-message]");
    const refresh = main.querySelector("#refreshReservations");
    const filter = main.querySelector("#reservationFilter");
    const empty = main.querySelector("#noReservations");
    const endpoint = manager ? "/api/reservations/all" : "/api/reservations/mine";
    let records = [];
    let busy = false;
    let timer;

    // Ankstesnė app.js versija perduoda tik main ir session.
    function isActive() {
        return refresh.isConnected && !signal?.aborted;
    }

    function actionButton(text, action, record, name) {
        const button = document.createElement("button");
        button.type = "button";
        button.className = "reservation-" + action;
        button.textContent = text;
        button.addEventListener("click", () => {
            if (busy) return;
            const subject = manager ? record.userName + " – " + name : name;
            if (window.confirm(text + " rezervaciją?\n" + subject + "\n" + periodText(record)))
                load(action, record);
        });
        return button;
    }

    function render() {
        const now = Date.now();
        const fragment = document.createDocumentFragment();
        let visible = records;
        if (manager) {
            visible = records.filter(record => filter.value === "all" || stateOf(record, now) === filter.value);
            // Laukiantys prašymai viršuje, artimiausi pirmi. Likusi istorija jau surikiuota API.
            visible.sort((a, b) => {
                const aPending = stateOf(a, now) === "pending";
                const bPending = stateOf(b, now) === "pending";
                if (aPending && bPending) return Date.parse(a.startsAtUtc) - Date.parse(b.startsAtUtc);
                return Number(bPending) - Number(aPending);
            });
            empty.hidden = visible.length > 0;
            empty.textContent = records.length ? "Pasirinktos būsenos rezervacijų nėra." : "Kol kas rezervacijų nėra.";
        }
        for (const record of visible) {
            const row = document.createElement("li");
            const state = stateOf(record, now);
            const name = record.equipmentName + " (" + record.inventoryNumber + ")";
            const badge = document.createElement("strong");
            badge.className = "reservation-state " + state;
            badge.textContent = stateText(record, state, manager);
            row.append(equipmentTitle(record, name), badge);
            if (manager) {
                const owner = document.createElement("p");
                owner.textContent = "Naudotojas · " + record.userName;
                row.append(owner);
            }
            const period = document.createElement("p");
            period.textContent = periodText(record);
            if (state === "approved")
                period.append(Date.parse(record.startsAtUtc) <= now ? " · Vykstanti" : " · Būsima");
            row.append(period);
            if (record.cancelledAtUtc) {
                row.append(timeNote("Atšaukimo laikas", record.cancelledAtUtc));
            } else if (record.decidedAtUtc) {
                row.append(timeNote(state === "ended" ? "Patvirtinta" : "Sprendimo laikas", record.decidedAtUtc));
            }
            if (manager && state === "pending" && record.isMine) {
                const note = document.createElement("p");
                note.textContent = "Jūsų prašymą gali įvertinti kitas vadovas arba administratorius.";
                row.append(note);
            } else if (manager && state === "pending" && record.equipmentId != null) {
                const actions = document.createElement("div");
                actions.className = "reservation-actions";
                actions.append(actionButton("Patvirtinti", "approve", record, name),
                    actionButton("Atmesti", "reject", record, name));
                row.append(actions);
            } else if (!manager && (state === "pending" || state === "approved") && record.equipmentId != null) {
                row.append(actionButton("Atšaukti", "cancel", record, name));
            }
            fragment.append(row);
        }
        list.replaceChildren(fragment);
    }

    async function change(action, record) {
        const cancel = action === "cancel";
        const url = cancel
            ? "/api/equipment/" + record.equipmentId + "/reservations/" + record.id
            : "/api/reservations/" + record.id + "/" + action;
        const response = await session.send(url, { method: cancel ? "DELETE" : "POST" });
        if (response.status === 404 || response.status === 409) {
            const error = await response.json().catch(() => null);
            return error?.message || "Rezervacijos būsena pasikeitė.";
        }
        await requireSuccess(response);
        if (cancel) return "Rezervacija atšaukta.";
        return action === "approve" ? "Rezervacija patvirtinta." : "Rezervacija atmesta.";
    }

    function scheduleRefresh() {
        clearTimeout(timer);
        timer = undefined;
        if (manager || !isActive() || !records.some(r => stateOf(r, Date.now()) === "pending")) return;
        timer = setTimeout(() => {
            if (!document.hidden) load();
            else if (!signal) scheduleRefresh();
        }, 30000);
    }

    async function load(action, record) {
        if (busy || !isActive()) return;
        busy = true;
        refresh.disabled = true;
        if (manager) filter.disabled = true;
        let notice = "";
        try {
            if (action) notice = await change(action, record);
            if (!isActive()) return;
            const response = await session.send(endpoint, { cache: "no-store" });
            if (!isActive()) return;
            if (response.status === 403) {
                records = [];
                list.replaceChildren();
            }
            await requireSuccess(response);
            const next = await response.json();
            if (!isActive()) return;
            if (!manager && !action) notice = decisionNotice(records, next);
            records = next;
            render();
            message.textContent = notice || (!manager && !records.length ? "Kol kas rezervacijų nėra." : "");
        } catch (error) {
            if (!isActive()) return;
            message.textContent = notice
                ? notice + " Sąrašo įkelti nepavyko. Paspauskite „Atnaujinti sąrašą“."
                : error.message;
            if (notice) {
                records = [];
                list.replaceChildren();
            }
        } finally {
            busy = false;
            refresh.disabled = false;
            if (manager) filter.disabled = false;
            scheduleRefresh();
        }
    }

    signal?.addEventListener("abort", () => clearTimeout(timer), { once: true });
    refresh.addEventListener("click", () => load());
    if (manager) {
        filter.addEventListener("change", render);
    } else if (signal) {
        document.addEventListener("visibilitychange", () => {
            if (!document.hidden && timer) load();
        }, { signal });
    }
    message.textContent = "Įkeliamos rezervacijos…";
    await load();
}

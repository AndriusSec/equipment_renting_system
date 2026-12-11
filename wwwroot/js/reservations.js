import { requireSuccess } from "./api-response.js";

const localTime = new Intl.DateTimeFormat("lt-LT", { dateStyle: "medium", timeStyle: "short" });

export async function showReservations(main, session) {
    const list = main.querySelector("#myReservations");
    const message = main.querySelector("[data-message]");
    const refresh = main.querySelector("#refreshReservations");
    let busy = false;

    function render(records) {
        const now = Date.now();
        const fragment = document.createDocumentFragment();
        for (const record of records) {
            const start = new Date(record.startsAtUtc);
            const end = new Date(record.endsAtUtc);
            const row = document.createElement("li");
            const title = document.createElement("h2");
            const link = document.createElement("a");
            link.dataset.route = "";
            link.href = "/inventory.html?iranga=" + encodeURIComponent(record.equipmentId);
            link.textContent = record.equipmentName + " (" + record.inventoryNumber + ")";
            title.append(link);
            const period = document.createElement("p");
            period.textContent = localTime.format(start) + " – " + localTime.format(end);
            const state = document.createElement("p");
            if (end <= now) state.textContent = "Pasibaigusi";
            else if (start <= now) state.textContent = "Vykstanti";
            else state.textContent = "Būsima";
            row.append(title, period, state);
            if (end > now) {
                const cancel = document.createElement("button");
                cancel.type = "button";
                cancel.textContent = "Atšaukti";
                cancel.addEventListener("click", async () => {
                    if (busy || !window.confirm("Atšaukti rezervaciją: " + link.textContent + "?")) return;
                    busy = true;
                    cancel.disabled = true;
                    refresh.disabled = true;
                    try {
                        const url = "/api/equipment/" + record.equipmentId + "/reservations/" + record.id;
                        const result = await session.send(url, { method: "DELETE" });
                        if (result.status !== 404) await requireSuccess(result);
                        row.remove();
                        const alreadyGone = result.status === 404;
                        message.textContent = alreadyGone ? "Šios rezervacijos jau nėra." : "Rezervacija atšaukta.";
                        if (!list.children.length) message.textContent += " Rezervacijų sąrašas tuščias.";
                    } catch (error) { message.textContent = error.message; }
                    finally { busy = false; cancel.disabled = false; refresh.disabled = false; }
                });
                row.append(cancel);
            }
            fragment.append(row);
        }
        list.replaceChildren(fragment);
    }

    async function load() {
        if (busy) return;
        busy = true;
        refresh.disabled = true;
        message.textContent = "Įkeliamos tavo rezervacijos…";
        try {
            const response = await session.send("/api/reservations/mine", { cache: "no-store" });
            await requireSuccess(response);
            const records = await response.json();
            if (!main.isConnected) return;
            render(records);
            message.textContent = records.length ? "" : "Kol kas rezervacijų nėra.";
        } catch (error) { message.textContent = error.message; }
        finally { busy = false; refresh.disabled = false; }
    }

    refresh.addEventListener("click", load);
    await load();
}

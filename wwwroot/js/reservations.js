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
            const cancelled = record.cancelledAtUtc != null;
            const row = document.createElement("li");
            const title = document.createElement("h2");
            const name = record.equipmentName + " (" + record.inventoryNumber + ")";
            if (record.equipmentId != null) {
                const link = document.createElement("a");
                link.dataset.route = "";
                link.href = "/inventory.html?iranga=" + encodeURIComponent(record.equipmentId);
                link.textContent = name;
                title.append(link);
            } else {
                title.textContent = name;
            }

            const period = document.createElement("p");
            period.textContent = localTime.format(start) + " – " + localTime.format(end);
            const state = document.createElement("p");
            if (cancelled) state.textContent = "Atšaukta";
            else if (end <= now) state.textContent = "Pasibaigusi";
            else if (start <= now) state.textContent = "Vykstanti";
            else state.textContent = "Būsima";
            row.append(title, period, state);

            if (cancelled) {
                const stamp = document.createElement("time");
                stamp.dateTime = record.cancelledAtUtc;
                stamp.textContent = localTime.format(new Date(record.cancelledAtUtc));
                const note = document.createElement("p");
                note.append("Atšaukimo laikas: ", stamp);
                row.append(note);
            } else if (end > now && record.equipmentId != null) {
                const cancel = document.createElement("button");
                cancel.type = "button";
                cancel.textContent = "Atšaukti";
                cancel.addEventListener("click", async () => {
                    if (busy || !window.confirm("Atšaukti rezervaciją: " + name + "?")) return;
                    busy = true;
                    cancel.disabled = true;
                    refresh.disabled = true;
                    let notice = "";
                    try {
                        const url = "/api/equipment/" + record.equipmentId + "/reservations/" + record.id;
                        const result = await session.send(url, { method: "DELETE" });
                        if (result.status === 404) {
                            notice = "Rezervacija nerasta.";
                        } else {
                            await requireSuccess(result);
                            notice = "Rezervacija atšaukta.";
                        }
                        await fetchRecords(notice);
                    } catch (error) {
                        message.textContent = notice
                            ? notice + " Sąrašą gali įkelti mygtuku „Atnaujinti sąrašą“."
                            : error.message;
                    } finally {
                        busy = false;
                        cancel.disabled = notice !== "";
                        refresh.disabled = false;
                    }
                });
                row.append(cancel);
            }
            fragment.append(row);
        }
        list.replaceChildren(fragment);
    }

    async function fetchRecords(notice = "") {
        const response = await session.send("/api/reservations/mine", { cache: "no-store" });
        await requireSuccess(response);
        const records = await response.json();
        if (!main.isConnected) return;
        render(records);
        message.textContent = notice || (records.length ? "" : "Kol kas rezervacijų nėra.");
    }

    async function load() {
        if (busy) return;
        busy = true;
        refresh.disabled = true;
        message.textContent = "Įkeliamos tavo rezervacijos…";
        try {
            await fetchRecords();
        } catch (error) { message.textContent = error.message; }
        finally { busy = false; refresh.disabled = false; }
    }

    refresh.addEventListener("click", load);
    await load();
}

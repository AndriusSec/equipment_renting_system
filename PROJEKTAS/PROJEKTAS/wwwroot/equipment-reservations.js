import { getJson, requireSuccess, sendJson } from "./js/api-response.js?v=2";

const localTime = new Intl.DateTimeFormat("lt-LT", { dateStyle: "short", timeStyle: "short" });

export function createReservationControl(item, session, template) {
    const root = template.content.firstElementChild.cloneNode(true);
    const openButton = root.querySelector("button");
    const panel = root.querySelector("[data-panel]");
    const form = panel.querySelector("form");
    const controls = panel.querySelector("fieldset");
    const status = panel.querySelector("[role=status]");
    const availability = panel.querySelector("[data-availability]");
    const list = panel.querySelector("ul");
    const path = "/api/equipment/" + item.id + "/reservations";

    panel.id = "reservation-panel-" + item.id;
    openButton.setAttribute("aria-controls", panel.id);
    form.querySelector("legend").textContent = "Rezervuoti: " + item.name;
    openButton.addEventListener("click", togglePanel);
    form.addEventListener("submit", reserve);

    function togglePanel() {
        panel.hidden = !panel.hidden;
        openButton.setAttribute("aria-expanded", String(!panel.hidden));
        if (!panel.hidden) {
            status.textContent = "";
            loadSlots();
        }
    }

    function setBusy(busy) {
        openButton.disabled = busy;
        controls.disabled = busy;
        list.inert = busy;
    }

    async function loadSlots() {
        setBusy(true);
        try {
            const slots = await getJson(session, path);
            list.replaceChildren();
            availability.textContent = "Užimti laikotarpiai (vietos laiku)";
            if (slots.length === 0) {
                availability.textContent = "Ši įranga neturi būsimų ar vykstančių rezervacijų.";
            }
            for (const slot of slots) addSlot(slot);
        } catch {
            list.replaceChildren();
            availability.textContent = "Užimtumo gauti nepavyko. Uždaryk ir dar kartą atverk rezervavimą.";
        } finally {
            setBusy(false);
        }
    }

    function addSlot(slot) {
        const row = document.createElement("li");
        const start = localTime.format(new Date(slot.startsAtUtc));
        const end = localTime.format(new Date(slot.endsAtUtc));
        row.textContent = start + " – " + end;

        if (slot.isMine) {
            if (slot.awaitingApproval) row.append(" · Jūsų rezervacija laukia patvirtinimo ");
            else row.append(" · Jūsų rezervacija patvirtinta ");

            const button = document.createElement("button");
            button.type = "button";
            button.textContent = "Atšaukti";
            button.onclick = function () { cancel(slot.id); };
            row.append(button);
        }
        list.append(row);
    }

    async function cancel(id) {
        if (controls.disabled || !window.confirm("Atšaukti šią rezervaciją?")) return;
        setBusy(true);
        status.textContent = "";
        try {
            const response = await session.send(path + "/" + id, { method: "DELETE" });
            await requireSuccess(response);
            status.textContent = "Rezervacija atšaukta.";
        } catch (error) {
            status.textContent = error.message;
        }
        await loadSlots();
    }

    async function reserve(event) {
        event.preventDefault();
        if (controls.disabled) return;
        const fields = new FormData(form);
        const start = new Date(fields.get("startsAt"));
        const end = new Date(fields.get("endsAt"));
        if (!validPeriod(start, end)) {
            status.textContent = "Pasirink būsimą pradžią ir už ją vėlesnę pabaigą.";
            return;
        }

        // Formoje laikas vietinis. Serveriui siunčiame UTC.
        const data = { startsAt: start.toISOString(), endsAt: end.toISOString() };
        setBusy(true);
        status.textContent = "";
        try {
            const response = await sendJson(session, "POST", path, data);
            await requireSuccess(response);
            const receipt = await response.json();
            form.reset();
            status.textContent = resultMessage(receipt, response.status);
        } catch (error) {
            status.textContent = error.message;
        }
        // Net ir atmetus prašymą kitas klientas jau galėjo užimti šį laiką.
        await loadSlots();
    }

    return root;
}

function validPeriod(start, end) {
    if (Number.isNaN(start.getTime()) || Number.isNaN(end.getTime())) return false;
    return start > new Date() && end > start;
}

function resultMessage(receipt, status) {
    if (receipt.decision === "Approved") return "Jūsų rezervacija jau patvirtinta.";
    if (status === 200) return "Prašymas jau pateiktas. Laukiama patvirtinimo.";
    return "Prašymas pateiktas. Sprendimą matysite skiltyje „Mano rezervacijos“.";
}

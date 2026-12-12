function createReservationControl(item, session) {
    const root = document.createElement("div");
    const openButton = document.createElement("button");
    openButton.type = "button";
    openButton.textContent = "Rezervuoti";
    openButton.setAttribute("aria-expanded", "false");

    const panel = document.createElement("div");
    panel.hidden = true;
    panel.id = "reservation-panel-" + item.id;
    openButton.setAttribute("aria-controls", panel.id);

    const form = document.createElement("form");
    const controls = document.createElement("fieldset");
    const title = document.createElement("legend");
    title.textContent = "Rezervuoti: " + item.name;
    controls.append(title);
    function timeField(name) {
        const label = document.createElement("label");
        label.textContent = name + " ";
        const input = document.createElement("input");
        input.type = "datetime-local";
        input.required = true;
        label.append(input);
        controls.append(label, " ");
        return input;
    }
    const start = timeField("Nuo");
    const end = timeField("Iki");
    const confirm = document.createElement("button");
    confirm.type = "submit";
    confirm.textContent = "Pateikti prašymą";
    controls.append(confirm);
    form.append(controls);

    const status = document.createElement("p");
    status.setAttribute("role", "status");
    const availability = document.createElement("p");
    const list = document.createElement("ul");
    panel.append(form, status, availability, list);
    root.append(openButton, panel);

    const url = "/api/equipment/" + item.id + "/reservations";
    const format = new Intl.DateTimeFormat("lt-LT", { dateStyle: "short", timeStyle: "short" });
    let busy = false;
    async function checkResponse(response) {
        if (response.ok) return;
        const error = await response.json().catch(() => null);
        throw new Error(error?.message || "Užklausa nepavyko (HTTP " + response.status + ").");
    }

    async function loadSlots() {
        const response = await session.send(url, { cache: "no-store" });
        await checkResponse(response);
        const slots = await response.json();
        list.replaceChildren();
        availability.textContent = slots.length
            ? "Užimti laikotarpiai (vietos laiku)"
            : "Ši įranga neturi būsimų ar vykstančių rezervacijų.";
        for (const slot of slots) {
            const row = document.createElement("li");
            row.textContent = format.format(new Date(slot.startsAtUtc))
                + " – " + format.format(new Date(slot.endsAtUtc));
            if (slot.isMine) {
                row.append(slot.awaitingApproval
                    ? " · Jūsų rezervacija laukia patvirtinimo "
                    : " · Jūsų rezervacija patvirtinta ");
                const cancel = document.createElement("button");
                cancel.type = "button";
                cancel.textContent = "Atšaukti";
                cancel.addEventListener("click", () => {
                    if (!window.confirm("Atšaukti šią rezervaciją?")) return;
                    run(async () => {
                        await checkResponse(await session.send(url + "/" + slot.id, { method: "DELETE" }));
                        status.textContent = "Rezervacija atšaukta.";
                    });
                });
                row.append(cancel);
            }
            list.append(row);
        }
    }

    async function run(action) {
        if (busy) return;
        busy = true;
        openButton.disabled = true;
        controls.disabled = true;
        status.textContent = "";
        try {
            if (action) await action();
        } catch (error) {
            status.textContent = error.message || "Nepavyko susisiekti su serveriu.";
        }
        try {
            await loadSlots();
        } catch {
            list.replaceChildren();
            availability.textContent = "Užimtumo gauti nepavyko. Uždaryk ir dar kartą atverk rezervavimą.";
        } finally {
            openButton.disabled = false;
            controls.disabled = false;
            busy = false;
        }
    }

    openButton.addEventListener("click", () => {
        panel.hidden = !panel.hidden;
        openButton.setAttribute("aria-expanded", String(!panel.hidden));
        if (!panel.hidden) run();
    });

    form.addEventListener("submit", event => {
        event.preventDefault();
        const from = new Date(start.value);
        const until = new Date(end.value);
        if (!Number.isFinite(+from) || !Number.isFinite(+until) || from <= new Date() || until <= from) {
            status.textContent = "Pasirink būsimą pradžią ir už ją vėlesnę pabaigą.";
            return;
        }
        run(async () => {
            const response = await session.send(url, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ startsAt: from.toISOString(), endsAt: until.toISOString() })
            });
            await checkResponse(response);
            const receipt = await response.json();
            form.reset();
            if (receipt.decision === "Approved") {
                status.textContent = "Jūsų rezervacija jau patvirtinta.";
            } else if (response.status === 200) {
                status.textContent = "Prašymas jau pateiktas. Laukiama patvirtinimo.";
            } else {
                status.textContent = "Prašymas pateiktas. Sprendimą matysite skiltyje „Mano rezervacijos“.";
            }
        });
    });
    return root;
}

import { getJson, requireSuccess, sendJson } from "./api-response.js?v=2";
import { createReservationControl } from "../equipment-reservations.js?v=2";

const equipmentPath = "/api/equipment";

export async function showInventory(main, session, roles, url) {
    const list = main.querySelector("#equipmentList");
    const search = main.querySelector("#equipmentSearch");
    const message = main.querySelector("[data-message]");
    const empty = main.querySelector("#emptyList");
    const isAdmin = roles.includes("Admin");
    const canEdit = isAdmin || roles.includes("Manager");

    search.addEventListener("input", filter);
    message.textContent = "Įkeliamas inventorius…";
    const items = await getJson(session, equipmentPath);
    if (!main.isConnected) return;

    list.replaceChildren();
    message.textContent = "";
    const qrId = url.searchParams.get("iranga");
    if (qrId !== null) message.textContent = "Nurodyta įranga nerasta.";
    for (const item of items) {
        const row = addRow(item);
        if (String(item.id) === qrId) {
            search.value = item.inventoryNumber;
            row.querySelector("details").open = true;
            message.textContent = "";
        }
    }
    filter();
    if (canEdit) await prepareAddForm();

    // Paieška veikia jau atsisiųstame sąraše. Naujos GET užklausos nereikia.
    function filter() {
        const query = search.value.trim().toLocaleLowerCase("lt");
        let visible = 0;
        for (const row of list.children) {
            const matches = row.dataset.search.includes(query);
            row.hidden = !matches;
            if (matches) visible++;
        }
        empty.hidden = visible > 0;
        empty.textContent = "Tokios įrangos nerasta.";
        if (list.children.length === 0) empty.textContent = "Įrangos sąrašas tuščias.";
    }

    // cloneNode(true) nukopijuoja kortelę kartu su visais jos viduje esančiais elementais.
    function addRow(item) {
        const template = main.querySelector("#equipmentTemplate");
        const row = template.content.firstElementChild.cloneNode(true);
        row.dataset.id = item.id;
        updateTitle(row, item);
        row.querySelector("[data-category]").textContent = "Kategorija: " + (item.categoryName || "Nenurodyta");
        const description = item.description || "";
        row.querySelector("[data-description]").textContent = description.trim() || "Aprašymas nepateiktas.";

        const qr = row.querySelector("[data-qr]");
        const edit = row.querySelector("[data-edit]");
        const remove = row.querySelector("[data-remove]");

        qr.onclick = function () { showQr(item, qr); };
        if (canEdit) {
            edit.onclick = function () { renameItem(item, row, edit); };
        } else {
            edit.remove();
        }
        if (isAdmin) {
            remove.onclick = function () { deleteItem(item, row, remove); };
        } else {
            remove.remove();
        }

        if (!canEdit && roles.includes("User")) {
            const formTemplate = main.querySelector("#reservationTemplate");
            row.append(createReservationControl(item, session, formTemplate));
        }
        list.append(row);
        return row;
    }

    async function renameItem(item, row, button) {
        const answer = window.prompt("Naujas įrangos pavadinimas", item.name);
        if (answer === null) return;
        const name = answer.trim();
        if (name === "" || name === item.name) return;

        // PUT priima ir kitus įrangos laukus, todėl siunčiame esamas jų reikšmes.
        const data = {
            name: name,
            inventoryNumber: item.inventoryNumber,
            description: item.description,
            categoryId: item.categoryId
        };
        button.disabled = true;
        try {
            const response = await sendJson(session, "PUT", equipmentPath + "/" + item.id, data);
            await requireSuccess(response);
            item.name = name;
            updateTitle(row, item);
            filter();
            message.textContent = "Pavadinimas išsaugotas.";
        } catch (error) {
            message.textContent = error.message;
        } finally {
            button.disabled = false;
        }
    }

    async function deleteItem(item, row, button) {
        const title = row.querySelector("h2").textContent;
        if (!window.confirm("Ištrinti „" + title + "“?")) return;
        button.disabled = true;
        try {
            const response = await session.send(equipmentPath + "/" + item.id, { method: "DELETE" });
            await requireSuccess(response);
            row.remove();
            filter();
            message.textContent = "Ištrinta: " + title;
        } catch (error) {
            message.textContent = error.message;
        } finally {
            button.disabled = false;
        }
    }

    async function prepareAddForm() {
        const categories = await getJson(session, equipmentPath + "/categories");
        if (!main.isConnected) return;
        if (categories.length === 0) {
            message.textContent = "Kategorijų sąrašas tuščias.";
            return;
        }
        const form = main.querySelector("#addEquipmentForm");
        const select = form.elements.namedItem("categoryId");
        for (const category of categories) {
            select.add(new Option(category.name, category.id));
        }
        form.addEventListener("submit", addItem);
        main.querySelector("#addPanel").hidden = false;
    }

    async function addItem(event) {
        event.preventDefault();
        const form = event.currentTarget;
        const button = form.querySelector("button");
        if (button.disabled) return;

        const fields = new FormData(form);
        const category = form.elements.namedItem("categoryId").selectedOptions[0];
        const data = {
            name: fields.get("name").trim(),
            inventoryNumber: fields.get("inventoryNumber").trim(),
            description: fields.get("description").trim(),
            categoryId: Number(fields.get("categoryId"))
        };

        button.disabled = true;
        try {
            const response = await sendJson(session, "POST", equipmentPath, data);
            await requireSuccess(response);
            const item = await response.json();
            if (!main.isConnected) return;
            if (!item.categoryName) item.categoryName = category.text;
            addRow(item);
            form.reset();
            search.value = "";
            filter();
            message.textContent = "Pridėta: " + item.name + " (" + item.inventoryNumber + ").";
        } catch (error) {
            message.textContent = error.message;
        } finally {
            button.disabled = false;
        }
    }
}

// Keičiant pavadinimą kartu reikia atnaujinti ir paieškos tekstą.
function updateTitle(row, item) {
    row.querySelector("h2").textContent = item.name + " (" + item.inventoryNumber + ")";
    const fields = [item.name, item.inventoryNumber, item.categoryName];
    row.dataset.search = fields.join(" ").toLocaleLowerCase("lt");
}

function showQr(item, button) {
    button.disabled = true;
    button.textContent = "Kraunama…";

    const link = new URL("/inventory.html", location.origin);
    link.searchParams.set("iranga", item.id);
    const qr = new URL("https://api.qrserver.com/v1/create-qr-code/");
    qr.searchParams.set("data", link.href);
    qr.searchParams.set("size", "160x160");
    qr.searchParams.set("qzone", "4");

    const image = new Image(160, 160);
    image.alt = "Įrangos " + item.inventoryNumber + " QR kodas";
    image.onload = function () {
        button.replaceWith(image);
    };
    image.onerror = function () {
        button.disabled = false;
        button.textContent = "Nepavyko įkelti QR. Bandyti dar kartą";
    };
    image.src = qr.href;
}

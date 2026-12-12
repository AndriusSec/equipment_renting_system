import { requireSuccess } from "./api-response.js";

function button(text) {
    const element = document.createElement("button");
    element.type = "button";
    element.textContent = text;
    return element;
}

function equipmentQr(item) {
    const control = button("Rodyti QR");
    control.addEventListener("click", () => {
        control.disabled = true;
        control.textContent = "Kraunama…";
        const detailUrl = new URL("/inventory.html", location.origin);
        detailUrl.searchParams.set("iranga", item.id);
        const imageUrl = new URL("https://api.qrserver.com/v1/create-qr-code/");
        imageUrl.searchParams.set("data", detailUrl.href);
        imageUrl.searchParams.set("size", "160x160");
        imageUrl.searchParams.set("qzone", "4");
        const image = new Image(160, 160);
        image.alt = "Įrangos " + item.inventoryNumber + " QR kodas";
        image.onload = () => control.replaceWith(image);
        image.onerror = () => {
            control.disabled = false;
            control.textContent = "Nepavyko įkelti QR. Bandyti dar kartą";
        };
        image.src = imageUrl.href;
    });
    return control;
}

export async function showInventory(main, session, roles, url) {
    const list = main.querySelector("#equipmentList");
    const search = main.querySelector("#equipmentSearch");
    const empty = main.querySelector("#emptyList");
    const message = main.querySelector("[data-message]");
    const canEdit = roles.includes("Admin") || roles.includes("Manager");

    function filter() {
        const query = search.value.trim().toLocaleLowerCase("lt");
        let visible = 0;
        for (const row of list.children) {
            row.hidden = !row.dataset.search.includes(query);
            if (!row.hidden) visible++;
        }
        empty.hidden = visible > 0;
        empty.textContent = list.children.length ? "Tokios įrangos nerasta." : "Įrangos sąrašas tuščias.";
    }

    function addRow(item) {
        const row = document.createElement("li");
        row.dataset.id = String(item.id);
        const title = document.createElement("h2");
        function nameChanged() {
            title.textContent = item.name + " (" + item.inventoryNumber + ")";
            row.dataset.search = [item.name, item.inventoryNumber, item.categoryName].join(" ").toLocaleLowerCase("lt");
        }
        nameChanged();
        row.append(title, equipmentQr(item));
        if (canEdit) {
            const edit = button("Keisti pavadinimą");
            edit.addEventListener("click", async () => {
                const name = window.prompt("Naujas įrangos pavadinimas", item.name)?.trim();
                if (!name || name === item.name) return;
                edit.disabled = true;
                try {
                    await requireSuccess(await session.send("/api/equipment/" + item.id, {
                        method: "PUT", headers: { "Content-Type": "application/json" },
                        body: JSON.stringify({ name, inventoryNumber: item.inventoryNumber, description: item.description, categoryId: item.categoryId })
                    }));
                    item.name = name;
                    nameChanged();
                    filter();
                    message.textContent = "Pavadinimas išsaugotas.";
                } catch (error) { message.textContent = error.message; }
                finally { edit.disabled = false; }
            });
            row.append(edit);
        }
        if (roles.includes("Admin")) {
            const remove = button("Ištrinti");
            remove.addEventListener("click", async () => {
                if (!window.confirm("Ištrinti „" + item.name + "“ (" + item.inventoryNumber + ")?")) return;
                remove.disabled = true;
                try {
                    await requireSuccess(await session.send("/api/equipment/" + item.id, { method: "DELETE" }));
                    row.remove();
                    filter();
                    message.textContent = "Ištrinta: " + title.textContent;
                } catch (error) { message.textContent = error.message; }
                finally { remove.disabled = false; }
            });
            row.append(remove);
        }
        const details = document.createElement("details");
        const summary = document.createElement("summary");
        summary.textContent = "Aprašymas";
        const category = document.createElement("p");
        category.textContent = "Kategorija: " + (item.categoryName || "Nenurodyta");
        const description = document.createElement("p");
        description.textContent = item.description?.trim() || "Aprašymas nepateiktas.";
        details.append(summary, category, description);
        row.append(details);
        if (!canEdit && roles.includes("User")) row.append(createReservationControl(item, session));
        list.append(row);
    }

    search.addEventListener("input", filter);
    message.textContent = "Įkeliamas inventorius…";
    const response = await session.send("/api/equipment");
    await requireSuccess(response);
    const items = await response.json();
    if (!main.isConnected) return;
    items.forEach(addRow);
    message.textContent = "";
    const qrId = url.searchParams.get("iranga");
    if (qrId !== null) {
        const index = items.findIndex(item => String(item.id) === qrId);
        if (index >= 0) {
            search.value = items[index].inventoryNumber;
            list.children[index].querySelector("details").open = true;
        } else message.textContent = "Nurodyta įranga nerasta.";
    }
    filter();
    if (!canEdit) return;

    const form = main.querySelector("#addEquipmentForm");
    const select = form.elements.namedItem("categoryId");
    const categoryResponse = await session.send("/api/equipment/categories");
    await requireSuccess(categoryResponse);
    const categories = await categoryResponse.json();
    if (!main.isConnected) return;
    if (!categories.length) {
        message.textContent = "Kategorijų sąrašas tuščias.";
        return;
    }
    for (const category of categories) select.add(new Option(category.name, String(category.id)));
    main.querySelector("#addPanel").hidden = false;
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const save = form.querySelector("button");
        if (save.disabled) return;
        save.disabled = true;
        const fields = new FormData(form);
        const categoryName = select.selectedOptions[0]?.text;
        try {
            const result = await session.send("/api/equipment", {
                method: "POST", headers: { "Content-Type": "application/json" },
                body: JSON.stringify({
                    name: fields.get("name").trim(), inventoryNumber: fields.get("inventoryNumber").trim(),
                    description: fields.get("description").trim(), categoryId: Number(fields.get("categoryId"))
                })
            });
            await requireSuccess(result);
            const item = await result.json();
            if (!main.isConnected) return;
            addRow({ ...item, categoryName: item.categoryName ?? categoryName });
            form.reset();
            search.value = "";
            filter();
            message.textContent = "Pridėta: " + item.name + " (" + item.inventoryNumber + ").";
        } catch (error) { message.textContent = error.message; }
        finally { save.disabled = false; }
    });
}

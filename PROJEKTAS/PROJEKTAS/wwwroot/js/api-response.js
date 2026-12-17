// Ne visi klaidų atsakymai turi JSON turinį. Tokiu atveju rodome savo tekstą.
export async function readError(response, fallback) {
    try {
        const body = await response.json();
        if (body && typeof body.message === "string" && body.message.trim()) {
            return body.message;
        }
    } catch {
        return fallback;
    }
    return fallback;
}

export async function requireSuccess(response) {
    if (response.ok) return;

    let message = "Užklausa nepavyko (HTTP " + response.status + ").";
    if (response.status === 401) message = "Sesija baigėsi. Prisijunk iš naujo.";
    if (response.status === 403) message = "Ši paskyra neturi teisės atlikti veiksmo.";
    if (response.status === 429) message = "Per daug užklausų. Netrukus bandyk dar kartą.";

    const reason = await readError(response, message);
    throw new Error(reason);
}

// GET užklausos rezultatas – jau perskaityti duomenys.
export async function getJson(session, path) {
    const response = await session.send(path, { cache: "no-store" });
    await requireSuccess(response);
    return response.json();
}

// Grąžiname visą atsakymą, nes gali reikėti patikrinti HTTP būsenos kodą.
export function sendJson(session, method, path, data) {
    return session.send(path, {
        method: method,
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(data)
    });
}

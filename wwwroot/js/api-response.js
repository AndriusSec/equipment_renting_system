// API klaidos tekstą rodo konkretus veiksmas, kuriam nepavyko užklausa.
export async function requireSuccess(response) {
    if (response.ok) return;
    const body = await response.json().catch(() => null);
    if (typeof body?.message === "string") throw new Error(body.message);
    if (response.status === 401) throw new Error("Sesija baigėsi. Prisijunk iš naujo.");
    if (response.status === 403) throw new Error("Ši paskyra neturi teisės atlikti veiksmo.");
    if (response.status === 429) throw new Error("Per daug užklausų. Netrukus bandyk dar kartą.");
    throw new Error("Užklausa nepavyko (HTTP " + response.status + ").");
}

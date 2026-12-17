// Naršyklė pati persiunčia HttpOnly slapuką. Jo reikšmės JS neskaito.
export function sessionRequest(action, sessionId, login, accessToken) {
    const options = {
        method: "POST",
        headers: {},
        mode: "same-origin",
        credentials: "same-origin",
        cache: "no-store",
        redirect: "error"
    };

    if (login) {
        options.headers["Content-Type"] = "application/json";
        options.body = JSON.stringify(login);
    } else {
        options.headers["X-Inventory-Session"] = String(sessionId);
    }
    if (accessToken) options.headers.Authorization = "Bearer " + accessToken;

    function sendRequest() {
        return fetch("/api/authentication/" + action, options);
    }

    // Skirtukai turi bendrą slapuką. Leidžiame jį keisti po vieną.
    if (navigator.locks) return navigator.locks.request("inventory-auth", sendRequest);
    return sendRequest();
}

export function createApiSession(loginResult, onExpired) {
    const sessionId = loginResult.sessionId;
    let accessToken = loginResult.accessToken;
    let refreshInProgress = null;
    let loggingOut = false;

    if (!accessToken || !Number.isInteger(sessionId) || !Array.isArray(loginResult.roles)) {
        throw new Error("Nepavyko gauti prisijungimo duomenų. Atnaujinkite puslapį.");
    }

    function expire() {
        if (loggingOut || !accessToken) return;
        accessToken = "";
        onExpired();
    }

    // Prieigos žetoną laikome tik šio skirtuko atmintyje.
    function sendWithToken(url, options) {
        const request = new Request(url, options);
        request.headers.set("Authorization", "Bearer " + accessToken);
        return fetch(request);
    }

    async function refresh() {
        try {
            const response = await sessionRequest("refresh-token", sessionId);
            if (response.status === 401 || response.status === 403) expire();
            if (response.status !== 200) return response;

            const result = await response.json();
            // Kitame skirtuke galėjo prisijungti kitas žmogus.
            if (result.sessionId !== sessionId || !result.accessToken) {
                expire();
                return new Response(null, { status: 401 });
            }
            accessToken = result.accessToken;
            return response;
        } finally {
            refreshInProgress = null;
        }
    }

    async function send(path, options = {}) {
        const url = new URL(path, location.origin);
        if (url.origin !== location.origin || !url.pathname.startsWith("/api/")) {
            throw new Error("Sesijos užklausos skirtos tik šios sistemos API.");
        }
        if (loggingOut || !accessToken) return new Response(null, { status: 401 });

        const firstToken = accessToken;
        const response = await sendWithToken(url, options);
        if (response.status !== 401 || loggingOut || !accessToken) return response;

        // Kelios užklausos gali gauti 401 kartu. Visos laukia to paties atnaujinimo.
        if (accessToken === firstToken) {
            if (!refreshInProgress) refreshInProgress = refresh();
            const result = await refreshInProgress;
            if (!result.ok) return result.clone();
        }

        // Tą pačią užklausą kartojame daugiausia vieną kartą.
        if (loggingOut || !accessToken) return response;
        const retry = await sendWithToken(url, options);
        if (retry.status === 401) expire();
        return retry;
    }

    async function logout() {
        loggingOut = true;
        try {
            // Net jeigu žetono atnaujinti nepavyko, bandome atsijungti.
            if (refreshInProgress) await Promise.allSettled([refreshInProgress]);
            const response = await sessionRequest("logout", sessionId, null, accessToken);
            if (response.ok || response.status === 401) accessToken = "";
            return response;
        } finally {
            loggingOut = false;
        }
    }

    return { send, logout, sessionId };
}

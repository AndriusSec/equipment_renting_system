// Skirtukai dalijasi tuo pačiu HttpOnly slapuku. Jo reikšmės JS neskaito.
function sessionRequest(action, sessionId, login, accessToken) {
    const headers = {};
    if (accessToken) headers.Authorization = "Bearer " + accessToken;
    if (login) headers["Content-Type"] = "application/json";
    else headers["X-Inventory-Session"] = String(sessionId);

    const send = () => fetch("/api/authentication/" + action, {
        method: "POST",
        headers,
        mode: "same-origin",
        credentials: "same-origin",
        cache: "no-store",
        redirect: "error",
        body: login ? JSON.stringify(login) : undefined
    });
    // Tik vienas skirtukas vienu metu gali pakeisti slapuką.
    return navigator.locks ? navigator.locks.request("inventory-auth", send) : send();
}

function createApiSession(loginResult, onExpired) {
    const sessionId = loginResult.sessionId;
    let accessToken = loginResult.accessToken;
    let refreshInProgress = null;
    let loggingOut = false;

    if (!accessToken || !Number.isInteger(sessionId) || !Array.isArray(loginResult.roles)) {
        throw new Error("Nepavyko gauti prisijungimo duomenų. Atnaujinkite puslapį.");
    }

    async function refresh() {
        const response = await sessionRequest("refresh-token", sessionId);
        if (response.status === 200) {
            const result = await response.json();
            if (result.sessionId !== sessionId || !result.accessToken) {
                accessToken = "";
                onExpired();
                return new Response(null, { status: 401 });
            }
            accessToken = result.accessToken;
        } else if ([401, 403].includes(response.status) && !loggingOut) {
            accessToken = "";
            onExpired();
        }
        return response;
    }

    async function send(path, options = {}) {
        const url = new URL(path, window.location.origin);
        if (url.origin !== window.location.origin || !url.pathname.startsWith("/api/")) {
            throw new Error("Sesijos užklausos skirtos tik šios sistemos API.");
        }

        if (loggingOut || !accessToken) return new Response(null, { status: 401 });

        const headers = new Headers(options.headers);
        const initialToken = accessToken;
        headers.set("Authorization", "Bearer " + initialToken);
        const response = await fetch(url, { ...options, headers });
        if (response.status !== 401 || loggingOut || !accessToken) return response;

        // Kelioms užklausoms gavus 401, žetonas atnaujinamas tik kartą.
        if (accessToken === initialToken) {
            refreshInProgress ??= refresh().finally(() => { refreshInProgress = null; });
            const refreshed = await refreshInProgress;
            if (!refreshed.ok) return refreshed.clone();
        }

        if (loggingOut || !accessToken) return response;
        headers.set("Authorization", "Bearer " + accessToken);
        const retry = await fetch(url, { ...options, headers });
        if (retry.status === 401 && !loggingOut && accessToken) {
            accessToken = "";
            onExpired();
        }
        return retry;
    }

    async function logout() {
        loggingOut = true;
        try {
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

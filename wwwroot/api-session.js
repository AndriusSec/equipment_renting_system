// One instance per login. Tokens live only in this page's memory.
function createApiSession(loginResult, onExpired) {
    let accessToken = loginResult.accessToken;
    let refreshToken = loginResult.refreshToken;
    let refreshInProgress = null;
    let loggingOut = false;

    if (!accessToken || !refreshToken) {
        throw new Error("Prisijungimo atsakyme trūksta žetonų.");
    }

    async function refresh() {
        const response = await fetch("/api/authentication/refresh-token", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ accessToken, refreshToken })
        });

        if (response.ok) {
            const pair = await response.json();
            if (!pair.accessToken || !pair.refreshToken) {
                throw new Error("Atnaujinimo atsakyme trūksta žetonų.");
            }
            accessToken = pair.accessToken;
            refreshToken = pair.refreshToken;
        } else if ([400, 401, 403].includes(response.status) && !loggingOut) {
            accessToken = "";
            refreshToken = "";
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

        // A different request might already have replaced the rejected token.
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
            refreshToken = "";
            onExpired();
        }
        return retry;
    }

    async function logout() {
        loggingOut = true;
        try {
            // A refresh already in flight may rotate the token we need to revoke.
            if (refreshInProgress) await refreshInProgress;
            const response = await fetch("/api/authentication/logout", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ refreshToken })
            });
            if (response.ok) {
                accessToken = "";
                refreshToken = "";
            }
            return response;
        } finally {
            loggingOut = false;
        }
    }

    return { send, logout };
}

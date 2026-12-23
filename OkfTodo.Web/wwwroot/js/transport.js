(function () {
  'use strict';

  const state = {
    csrfToken: null,
    user: null,
    activeWorkspaceId: null,
    activeRole: null,
    isPersonalMode: false,
    workspaces: [],
    receiver: null,
    readyPromise: null
  };

  async function bootstrapSession() {
    const res = await fetch('/api/auth/me', { credentials: 'same-origin' });
    if (!res.ok) {
      window.location.href = '/login.html';
      return false;
    }

    const data = await res.json();
    state.csrfToken = data.csrfToken;
    state.isPersonalMode = !!data.isPersonalMode;

    if (!data.authenticated) {
      window.location.href = '/login.html';
      return false;
    }

    state.user = data.user;
    state.activeWorkspaceId = data.activeWorkspaceId;
    state.activeRole = data.activeRole;
    state.workspaces = data.workspaces || [];
    renderWebShellBar();
    return true;
  }

  state.readyPromise = bootstrapSession();

  function dispatchResponse(responseObj) {
    if (typeof state.receiver === 'function') {
      state.receiver(JSON.stringify(responseObj));
    }
  }

  // Shim window.external so existing OKF-Todo app.js communicates over HTTPS /api/bridge
  window.external = {
    receiveMessage: function (callback) {
      state.receiver = callback;
    },
    sendMessage: function (serializedMessage) {
      state.readyPromise.then(async function (ok) {
        if (!ok) return;
        let parsed = null;
        try {
          parsed = JSON.parse(serializedMessage);
        } catch {
          // fall through
        }

        const headers = { 'Content-Type': 'application/json' };
        if (state.csrfToken) {
          headers['X-CSRF-TOKEN'] = state.csrfToken;
        }
        if (state.activeWorkspaceId) {
          headers['X-Workspace-Id'] = state.activeWorkspaceId;
        }

        try {
          const res = await fetch('/api/bridge', {
            method: 'POST',
            credentials: 'same-origin',
            headers: headers,
            body: serializedMessage
          });

          if (res.status === 401) {
            window.location.href = '/login.html';
            return;
          }

          const text = await res.text();
          if (typeof state.receiver === 'function') {
            state.receiver(text);
          }
        } catch (err) {
          dispatchResponse({
            messageId: parsed && parsed.messageId ? parsed.messageId : null,
            type: parsed && parsed.type ? `${parsed.type}.result` : 'app.error',
            ok: false,
            payload: null,
            error: {
              code: 'NetworkError',
              message: err && err.message ? err.message : 'Network request failed.',
              details: {}
            }
          });
        }
      });
    }
  };

  function renderWebShellBar() {
    if (document.getElementById('okf-web-shell-bar')) return;

    const bar = document.createElement('div');
    bar.id = 'okf-web-shell-bar';
    bar.style.cssText =
      'display:flex;align-items:center;justify-content:space-between;gap:12px;padding:6px 14px;' +
      'background:#0f172a;color:#f8fafc;font-family:system-ui,-apple-system,sans-serif;font-size:13px;' +
      'border-bottom:1px solid #1e293b;position:sticky;top:0;z-index:9999;';

    const left = document.createElement('div');
    left.style.cssText = 'display:flex;align-items:center;gap:8px;';

    if (!state.isPersonalMode) {
      const wsLabel = document.createElement('span');
      wsLabel.textContent = 'Workspace:';
      wsLabel.style.color = '#94a3b8';
      left.appendChild(wsLabel);

      const select = document.createElement('select');
      select.id = 'okf-workspace-select';
      select.style.cssText = 'background:#1e293b;color:#f8fafc;border:1px solid #334155;border-radius:6px;padding:3px 8px;font-size:13px;';
      state.workspaces.forEach(function (ws) {
        const opt = document.createElement('option');
        opt.value = ws.id;
        opt.textContent = ws.name + (ws.isPersonal ? ' (Personal)' : ` (${ws.role})`);
        if (ws.id === state.activeWorkspaceId) opt.selected = true;
        select.appendChild(opt);
      });
      select.addEventListener('change', async function () {
        const wsId = select.value;
        await fetch(`/api/workspaces/${encodeURIComponent(wsId)}/select`, {
          method: 'POST',
          credentials: 'same-origin'
        });
        window.location.reload();
      });
      left.appendChild(select);

      const newWsBtn = makeBtn('+ New Workspace', async function () {
        const name = window.prompt('Shared workspace name:');
        if (!name || !name.trim()) return;
        const res = await fetch('/api/workspaces', {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ name: name.trim() })
        });
        if (res.ok) {
          const created = await res.json();
          await fetch(`/api/workspaces/${encodeURIComponent(created.id)}/select`, {
            method: 'POST',
            credentials: 'same-origin'
          });
          window.location.reload();
        }
      });
      left.appendChild(newWsBtn);

      const inviteBtn = makeBtn('Invite', async function () {
        const email = window.prompt('Email address to invite to this workspace:');
        if (!email || !email.trim()) return;
        const role = window.prompt('Role (Owner, Editor, Viewer):', 'Editor') || 'Editor';
        const res = await fetch(`/api/workspaces/${encodeURIComponent(state.activeWorkspaceId)}/invites`, {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ email: email.trim(), role: role.trim() })
        });
        const data = await res.json().catch(() => ({}));
        if (!res.ok) {
          window.alert(data.message || 'Could not create invite.');
          return;
        }
        const link = `${window.location.origin}/login.html?invite=${encodeURIComponent(data.token)}`;
        window.prompt('Share this invite link (valid until ' + data.expiresUtc + '):', link);
      });
      left.appendChild(inviteBtn);
    } else {
      const badge = document.createElement('span');
      badge.textContent = 'OKF Todo Web (Personal)';
      badge.style.fontWeight = '600';
      left.appendChild(badge);
    }

    const right = document.createElement('div');
    right.style.cssText = 'display:flex;align-items:center;gap:8px;';

    right.appendChild(makeBtn('MCP Tokens', async function () {
      const name = window.prompt('Create new MCP Personal Access Token — enter a label (or Cancel to skip):');
      if (!name || !name.trim()) return;
      const scopes = window.prompt('Scopes ("read,write" or "read"):', 'read,write') || 'read,write';
      const res = await fetch('/api/tokens', {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ name: name.trim(), workspaceId: state.activeWorkspaceId, scopes: scopes.trim() })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        window.alert(data.message || 'Could not create token.');
        return;
      }
      const mcpUrl = `${window.location.origin}/mcp`;
      window.prompt(
        `Copy your token now (shown once). MCP Streamable HTTP URL: ${mcpUrl}`,
        data.rawToken
      );
    }));

    right.appendChild(makeBtn('Export JSON', function () {
      window.location.href = '/api/workspaces/export';
    }));

    const userSpan = document.createElement('span');
    userSpan.textContent = `${state.user.displayName || state.user.email} (${state.activeRole || 'Member'})`;
    userSpan.style.color = '#cbd5e1';
    right.appendChild(userSpan);

    right.appendChild(makeBtn('Sign out', async function () {
      await fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin' });
      window.location.href = '/login.html';
    }));

    bar.appendChild(left);
    bar.appendChild(right);
    document.body.insertBefore(bar, document.body.firstChild);
  }

  function makeBtn(label, onClick) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.textContent = label;
    btn.style.cssText =
      'background:#1e293b;color:#e2e8f0;border:1px solid #334155;border-radius:6px;' +
      'padding:3px 9px;font-size:12px;cursor:pointer;';
    btn.addEventListener('click', onClick);
    return btn;
  }

  window.okfWebState = state;
})();

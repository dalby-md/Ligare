(function () {
  'use strict';

  const state = {
    csrfToken: null,
    user: null,
    activeWorkspaceId: null,
    workspaceRevision: null,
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
    state.workspaceRevision = data.workspaceRevision;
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

  // Shim window.external so existing Ligare app.js communicates over HTTPS /api/bridge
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
      'border-bottom:1px solid #1e293b;position:sticky;top:0;';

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

      const newWsBtn = makeBtn('+ New Workspace', function () {
        openNewWorkspaceModal(newWsBtn);
      });
      left.appendChild(newWsBtn);

      const inviteBtn = makeBtn('Invite', function () {
        openInviteModal(inviteBtn);
      });
      left.appendChild(inviteBtn);
    } else {
      const badge = document.createElement('span');
      badge.textContent = 'Ligare (Personal)';
      badge.style.fontWeight = '600';
      left.appendChild(badge);
    }

    const right = document.createElement('div');
    right.style.cssText = 'display:flex;align-items:center;gap:8px;';

    const tokensBtn = makeBtn('MCP Tokens', function () {
      openMcpTokenModal(tokensBtn);
    });
    right.appendChild(tokensBtn);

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

  function ensureWebModal() {
    let overlay = document.getElementById('web-shell-modal-overlay');
    if (overlay) return overlay;

    overlay = document.createElement('div');
    overlay.id = 'web-shell-modal-overlay';
    overlay.className = 'modal-overlay';
    overlay.hidden = true;
    overlay.innerHTML =
      '<section class="web-shell-modal" role="dialog" aria-modal="true" aria-labelledby="web-shell-modal-title">' +
        '<header class="web-shell-modal-header">' +
          '<h2 id="web-shell-modal-title"></h2>' +
          '<button id="web-shell-modal-close" class="web-shell-modal-close" type="button" aria-label="Close dialog" title="Close (Esc)">Esc</button>' +
        '</header>' +
        '<form id="web-shell-modal-form" novalidate>' +
          '<div id="web-shell-modal-body" class="web-shell-modal-body"></div>' +
          '<footer id="web-shell-modal-actions" class="web-shell-modal-actions"></footer>' +
        '</form>' +
      '</section>';

    document.body.appendChild(overlay);
    return overlay;
  }

  function openWebModal({ title, triggerEl, buildBody, submitLabel, onSubmit }) {
    const overlay = ensureWebModal();
    const titleEl = overlay.querySelector('#web-shell-modal-title');
    const closeBtn = overlay.querySelector('#web-shell-modal-close');
    const form = overlay.querySelector('#web-shell-modal-form');
    const body = overlay.querySelector('#web-shell-modal-body');
    const actions = overlay.querySelector('#web-shell-modal-actions');

    titleEl.textContent = title;
    body.innerHTML = '';
    actions.innerHTML = '';

    const errorEl = document.createElement('p');
    errorEl.className = 'web-shell-modal-error';
    errorEl.setAttribute('role', 'alert');
    errorEl.hidden = true;

    function showError(msg) {
      errorEl.textContent = msg;
      errorEl.hidden = !msg;
    }

    function close() {
      overlay.hidden = true;
      document.removeEventListener('keydown', onKeyDown, true);
      overlay.removeEventListener('click', onBackdropClick);
      closeBtn.removeEventListener('click', close);
      form.onsubmit = null;
      if (triggerEl && typeof triggerEl.focus === 'function') {
        triggerEl.focus();
      }
    }

    function onKeyDown(e) {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopPropagation();
        close();
      }
    }

    function onBackdropClick(e) {
      if (e.target === overlay) close();
    }

    function setFooter(buttons) {
      actions.innerHTML = '';
      buttons.forEach(function (b) { actions.appendChild(b); });
    }

    const cancelBtn = document.createElement('button');
    cancelBtn.type = 'button';
    cancelBtn.className = 'web-shell-btn-secondary';
    cancelBtn.textContent = 'Cancel';
    cancelBtn.addEventListener('click', close);

    const submitBtn = document.createElement('button');
    submitBtn.type = 'submit';
    submitBtn.className = 'web-shell-btn-primary';
    submitBtn.textContent = submitLabel || 'Save';

    setFooter([cancelBtn, submitBtn]);

    const helpers = { body, errorEl, showError, close, setFooter, submitBtn };
    const focusTarget = buildBody(helpers);
    body.appendChild(errorEl);

    form.onsubmit = async function (e) {
      e.preventDefault();
      showError('');
      if (typeof onSubmit !== 'function') return;
      submitBtn.disabled = true;
      try {
        await onSubmit(helpers);
      } catch (err) {
        showError(err && err.message ? err.message : 'Something went wrong.');
      } finally {
        submitBtn.disabled = false;
      }
    };

    overlay.hidden = false;
    document.addEventListener('keydown', onKeyDown, true);
    overlay.addEventListener('click', onBackdropClick);
    closeBtn.addEventListener('click', close);

    setTimeout(function () {
      if (focusTarget && typeof focusTarget.focus === 'function') {
        focusTarget.focus();
        if (typeof focusTarget.select === 'function') focusTarget.select();
      }
    }, 0);
  }

  function makeField(id, labelText, inputEl) {
    const wrap = document.createElement('div');
    wrap.className = 'web-shell-modal-field';
    const label = document.createElement('label');
    label.htmlFor = id;
    label.textContent = labelText;
    inputEl.id = id;
    wrap.append(label, inputEl);
    return wrap;
  }

  function makeCopyField(id, labelText, value) {
    const wrap = document.createElement('div');
    wrap.className = 'web-shell-modal-field';
    const label = document.createElement('label');
    label.htmlFor = id;
    label.textContent = labelText;

    const row = document.createElement('div');
    row.className = 'web-shell-copy-row';

    const input = document.createElement('input');
    input.id = id;
    input.type = 'text';
    input.readOnly = true;
    input.value = value;
    input.addEventListener('focus', function () { input.select(); });

    const copyBtn = document.createElement('button');
    copyBtn.type = 'button';
    copyBtn.className = 'web-shell-btn-secondary';
    copyBtn.textContent = 'Copy';
    copyBtn.addEventListener('click', async function () {
      try {
        await navigator.clipboard.writeText(value);
      } catch {
        input.select();
        document.execCommand('copy');
      }
      copyBtn.textContent = 'Copied!';
      setTimeout(function () { copyBtn.textContent = 'Copy'; }, 1800);
    });

    row.append(input, copyBtn);
    wrap.append(label, row);
    return { wrap, input };
  }

  function openNewWorkspaceModal(triggerEl) {
    let nameInput;
    openWebModal({
      title: 'New shared workspace',
      triggerEl,
      submitLabel: 'Create workspace',
      buildBody: function ({ body }) {
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = 'Create a shared workspace for your team with its own task lists, members, and roles.';
        nameInput = document.createElement('input');
        nameInput.type = 'text';
        nameInput.placeholder = 'e.g. Product Team';
        nameInput.maxLength = 120;
        nameInput.required = true;
        body.append(desc, makeField('ws-create-name', 'Shared workspace name', nameInput));
        return nameInput;
      },
      onSubmit: async function ({ showError }) {
        const name = nameInput.value.trim();
        if (!name) {
          showError('Please enter a workspace name.');
          nameInput.focus();
          return;
        }
        const res = await fetch('/api/workspaces', {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ name })
        });
        const data = await res.json().catch(function () { return {}; });
        if (!res.ok) {
          showError(data.message || 'Could not create workspace.');
          return;
        }
        await fetch(`/api/workspaces/${encodeURIComponent(data.id)}/select`, {
          method: 'POST',
          credentials: 'same-origin'
        });
        window.location.reload();
      }
    });
  }

  function openInviteModal(triggerEl) {
    let emailInput;
    let roleSelect;
    openWebModal({
      title: 'Invite to workspace',
      triggerEl,
      submitLabel: 'Create invite link',
      buildBody: function ({ body }) {
        emailInput = document.createElement('input');
        emailInput.type = 'email';
        emailInput.placeholder = 'colleague@example.com';
        emailInput.required = true;

        roleSelect = document.createElement('select');
        ['Editor', 'Viewer', 'Owner'].forEach(function (r) {
          const opt = document.createElement('option');
          opt.value = r;
          opt.textContent = r;
          roleSelect.appendChild(opt);
        });

        body.append(
          makeField('ws-invite-email', 'Email address', emailInput),
          makeField('ws-invite-role', 'Workspace role', roleSelect)
        );
        return emailInput;
      },
      onSubmit: async function ({ body, errorEl, showError, close, setFooter }) {
        const email = emailInput.value.trim();
        if (!email) {
          showError('Please enter an email address.');
          emailInput.focus();
          return;
        }
        const res = await fetch(`/api/workspaces/${encodeURIComponent(state.activeWorkspaceId)}/invites`, {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ email, role: roleSelect.value })
        });
        const data = await res.json().catch(function () { return {}; });
        if (!res.ok) {
          showError(data.message || 'Could not create invite.');
          return;
        }
        const link = `${window.location.origin}/login.html?invite=${encodeURIComponent(data.token)}`;
        body.innerHTML = '';
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = `Share this invite link with ${email} (valid until ${data.expiresUtc}):`;
        const copyField = makeCopyField('ws-invite-link', 'Invite link', link);
        body.append(desc, copyField.wrap, errorEl);

        const doneBtn = document.createElement('button');
        doneBtn.type = 'button';
        doneBtn.className = 'web-shell-btn-primary';
        doneBtn.textContent = 'Done';
        doneBtn.addEventListener('click', close);
        setFooter([doneBtn]);
        copyField.input.focus();
      }
    });
  }

  function openMcpTokenModal(triggerEl) {
    let labelInput;
    let scopeSelect;
    openWebModal({
      title: 'Create MCP Personal Access Token',
      triggerEl,
      submitLabel: 'Generate token',
      buildBody: function ({ body }) {
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = 'Generate a scoped Bearer token for remote AI / MCP clients targeting the active workspace.';

        labelInput = document.createElement('input');
        labelInput.type = 'text';
        labelInput.placeholder = 'e.g. Claude Desktop';
        labelInput.required = true;

        scopeSelect = document.createElement('select');
        [
          { value: 'read,write', label: 'Read & write (read,write)' },
          { value: 'read', label: 'Read-only (read)' }
        ].forEach(function (item) {
          const opt = document.createElement('option');
          opt.value = item.value;
          opt.textContent = item.label;
          scopeSelect.appendChild(opt);
        });

        body.append(
          desc,
          makeField('mcp-token-name', 'Token label', labelInput),
          makeField('mcp-token-scopes', 'Scopes', scopeSelect)
        );
        return labelInput;
      },
      onSubmit: async function ({ body, errorEl, showError, close, setFooter }) {
        const name = labelInput.value.trim();
        if (!name) {
          showError('Please enter a token label.');
          labelInput.focus();
          return;
        }
        const res = await fetch('/api/tokens', {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            name,
            workspaceId: state.activeWorkspaceId,
            scopes: scopeSelect.value
          })
        });
        const data = await res.json().catch(function () { return {}; });
        if (!res.ok) {
          showError(data.message || 'Could not create token.');
          return;
        }
        const mcpUrl = `${window.location.origin}/mcp`;
        body.innerHTML = '';
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = 'Copy your token now — for security, it is only shown once.';
        const tokenCopy = makeCopyField('mcp-token-value', 'Personal Access Token', data.rawToken);
        const urlCopy = makeCopyField('mcp-server-url', 'MCP Streamable HTTP URL', mcpUrl);
        body.append(desc, tokenCopy.wrap, urlCopy.wrap, errorEl);

        const doneBtn = document.createElement('button');
        doneBtn.type = 'button';
        doneBtn.className = 'web-shell-btn-primary';
        doneBtn.textContent = 'Done';
        doneBtn.addEventListener('click', close);
        setFooter([doneBtn]);
        tokenCopy.input.focus();
      }
    });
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

  // Check only while visible. A failed check must not interrupt an edit or sign the user out.
  state.watchWorkspace = function (refresh) {
    if (!state.activeWorkspaceId || !state.workspaceRevision) return;
    let timer;
    let checking = false;

    function schedule() {
      if (!document.hidden) timer = window.setTimeout(check, 10000);
    }

    async function check() {
      if (checking || document.hidden) return;
      checking = true;
      try {
        const response = await fetch('/api/workspaces/revision', {
          credentials: 'same-origin',
          headers: { 'X-Workspace-Id': state.activeWorkspaceId },
          cache: 'no-store',
          signal: AbortSignal.timeout(10000)
        });
        if (!response.ok) return;
        const { revision } = await response.json();
        if (revision && revision !== state.workspaceRevision && !document.hidden && await refresh()) {
          state.workspaceRevision = revision;
        }
      } catch (error) {
        console.warn('Workspace refresh failed. Will retry.', error);
      } finally {
        checking = false;
        schedule();
      }
    }

    document.addEventListener('visibilitychange', function () {
      window.clearTimeout(timer);
      if (!document.hidden) check();
    });
    schedule();
  };

  window.okfWebState = state;
})();

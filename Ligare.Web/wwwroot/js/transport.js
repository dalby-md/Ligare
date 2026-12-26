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
    demo: null,
    receiver: null,
    readyPromise: null
  };

  function formatDemoUtc(isoString) {
    if (!isoString) return '';
    const d = new Date(isoString);
    if (Number.isNaN(d.getTime())) return String(isoString);
    const pad = (n) => String(n).padStart(2, '0');
    return `${d.getUTCFullYear()}-${pad(d.getUTCMonth() + 1)}-${pad(d.getUTCDate())} ${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())} UTC`;
  }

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
    state.demo = data.demo || null;
    renderWebShellBar();
    renderDemoWarningBar();
    if (state.demo && state.demo.enabled && state.demo.requiresAcknowledgement) {
      showDemoAcknowledgementModal();
    }
    return true;
  }

  state.readyPromise = bootstrapSession();

  function dispatchResponse(responseObj) {
    if (typeof state.receiver === 'function') {
      state.receiver(JSON.stringify(responseObj));
    }
  }

  window.ligareBridge = {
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

    const importBtn = makeBtn('Import JSON', function () {
      startWorkspaceJsonImport(importBtn);
    });
    right.appendChild(importBtn);

    const exportBtn = makeBtn('Export JSON', function () {
      openJsonExportDialog(exportBtn);
    });
    right.appendChild(exportBtn);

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

  function renderDemoWarningBar() {
    const existing = document.getElementById('okf-demo-warning-bar');
    if (existing) existing.remove();

    const demo = state.demo;
    if (!demo || !demo.enabled) return;
    if (!demo.userExpiresUtc && !demo.activeWorkspaceExpiresUtc) return;

    const userDate = formatDemoUtc(demo.userExpiresUtc);
    const wsDate = formatDemoUtc(demo.activeWorkspaceExpiresUtc);
    let message = '';

    if (!demo.isExempt) {
      if (!demo.activeWorkspaceExpiresUtc) {
        message = `Demo warning: Your account will be permanently deleted on ${userDate}. This workspace is owned by a System Admin and does not expire.`;
      } else if (demo.activeWorkspaceExpiresUtc === demo.userExpiresUtc) {
        message = `Demo warning: Your account and this workspace will be permanently deleted on ${userDate}.`;
      } else {
        message = `Demo warning: Your account will be permanently deleted on ${userDate} · This workspace will be permanently deleted on ${wsDate} (follows owner).`;
      }
    } else if (demo.activeWorkspaceExpiresUtc) {
      message = `Demo warning: This workspace will be permanently deleted on ${wsDate} (follows owner). Your System Admin account is exempt.`;
    }

    if (!message) return;

    const warnBar = document.createElement('div');
    warnBar.id = 'okf-demo-warning-bar';
    warnBar.classList.add('is-blinking');
    warnBar.setAttribute('role', 'alert');
    warnBar.textContent = message;
    window.setTimeout(function () {
      warnBar.classList.remove('is-blinking');
    }, 5000);

    const shellBar = document.getElementById('okf-web-shell-bar');
    if (shellBar && shellBar.parentNode) {
      shellBar.parentNode.insertBefore(warnBar, shellBar.nextSibling);
    } else {
      document.body.insertBefore(warnBar, document.body.firstChild);
    }
  }

  function showDemoAcknowledgementModal() {
    return new Promise(function (resolve) {
      const demo = state.demo;
      const overlay = document.createElement('div');
      overlay.id = 'demo-ack-overlay';
      overlay.className = 'modal-overlay';

      const dialog = document.createElement('section');
      dialog.className = 'web-shell-modal demo-ack-modal';
      dialog.setAttribute('role', 'alertdialog');
      dialog.setAttribute('aria-modal', 'true');
      dialog.setAttribute('aria-labelledby', 'demo-ack-title');

      const header = document.createElement('header');
      header.className = 'web-shell-modal-header';
      const title = document.createElement('h2');
      title.id = 'demo-ack-title';
      title.textContent = 'Demo instance — automatic deletion warning';
      header.appendChild(title);

      const form = document.createElement('form');
      form.noValidate = true;

      const body = document.createElement('div');
      body.className = 'web-shell-modal-body';

      const warning = document.createElement('div');
      warning.className = 'demo-ack-warning';
      const days = Number(demo.retentionDays) || 0;
      const dayLabel = days === 1 ? '1 day' : `${days} days`;
      const p1 = document.createElement('p');
      p1.textContent = `This is a personal demo instance. Non-admin accounts, workspaces, and data can be deleted at any time, and ${dayLabel} after creation at the latest. This cannot be undone.`;
      const p2 = document.createElement('p');
      p2.style.marginTop = '8px';
      const userDate = formatDemoUtc(demo.userExpiresUtc);
      if (demo.activeWorkspaceExpiresUtc && demo.activeWorkspaceExpiresUtc !== demo.userExpiresUtc) {
        p2.textContent = `Your account deletion date: ${userDate}. Active workspace deletion date (follows owner): ${formatDemoUtc(demo.activeWorkspaceExpiresUtc)}.`;
      } else if (demo.activeWorkspaceExpiresUtc) {
        p2.textContent = `Your account and personal workspace deletion date: ${userDate}.`;
      } else {
        p2.textContent = `Your account deletion date: ${userDate}.`;
      }
      warning.append(p1, p2);

      const instruction = document.createElement('p');
      instruction.className = 'web-shell-modal-desc';
      instruction.textContent = 'Type UNDERSTOOD below to acknowledge and continue.';

      const input = document.createElement('input');
      input.type = 'text';
      input.autocomplete = 'off';
      input.placeholder = 'Type UNDERSTOOD';

      const errorEl = document.createElement('p');
      errorEl.className = 'web-shell-modal-error';
      errorEl.setAttribute('role', 'alert');
      errorEl.hidden = true;

      body.append(warning, instruction, makeField('demo-ack-input', 'Confirmation', input), errorEl);

      const actions = document.createElement('footer');
      actions.className = 'web-shell-modal-actions';

      const signOutBtn = document.createElement('button');
      signOutBtn.type = 'button';
      signOutBtn.className = 'web-shell-btn-secondary';
      signOutBtn.textContent = 'Sign out';
      signOutBtn.addEventListener('click', async function () {
        await fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin' });
        window.location.href = '/login.html';
      });

      const continueBtn = document.createElement('button');
      continueBtn.type = 'submit';
      continueBtn.className = 'web-shell-btn-primary';
      continueBtn.textContent = 'Continue';
      continueBtn.disabled = true;

      input.addEventListener('input', function () {
        continueBtn.disabled = input.value.trim() !== 'UNDERSTOOD';
        errorEl.hidden = true;
      });

      actions.append(signOutBtn, continueBtn);
      form.append(body, actions);
      dialog.append(header, form);
      overlay.appendChild(dialog);

      // Block Escape and backdrop clicks; user must type UNDERSTOOD or Sign out.
      function onKeyDown(e) {
        if (e.key === 'Escape') {
          e.preventDefault();
          e.stopPropagation();
        }
      }
      document.addEventListener('keydown', onKeyDown, true);

      form.addEventListener('submit', async function (e) {
        e.preventDefault();
        if (input.value.trim() !== 'UNDERSTOOD') {
          errorEl.textContent = 'Please type UNDERSTOOD to continue.';
          errorEl.hidden = false;
          return;
        }
        continueBtn.disabled = true;
        try {
          const headers = { 'Content-Type': 'application/json' };
          if (state.csrfToken) headers['X-CSRF-TOKEN'] = state.csrfToken;
          const res = await fetch('/api/auth/demo-acknowledge', {
            method: 'POST',
            credentials: 'same-origin',
            headers,
            body: JSON.stringify({ confirmation: 'UNDERSTOOD' })
          });
          const data = await res.json().catch(function () { return {}; });
          if (!res.ok) {
            errorEl.textContent = data.message || 'Could not record acknowledgement.';
            errorEl.hidden = false;
            continueBtn.disabled = false;
            return;
          }
          if (state.demo) state.demo.requiresAcknowledgement = false;
          document.removeEventListener('keydown', onKeyDown, true);
          overlay.remove();
          resolve();
        } catch {
          errorEl.textContent = 'Network error. Please try again.';
          errorEl.hidden = false;
          continueBtn.disabled = false;
        }
      });

      document.body.appendChild(overlay);
      setTimeout(function () { input.focus(); }, 0);
    });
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

  function openWebModal({ title, triggerEl, buildBody, submitLabel, onSubmit, wide }) {
    const overlay = ensureWebModal();
    const dialog = overlay.querySelector('.web-shell-modal');
    if (dialog) dialog.classList.toggle('is-wide', !!wide);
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
      if (dialog) dialog.classList.remove('is-wide');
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
        const headers = { 'Content-Type': 'application/json' };
        if (state.csrfToken) headers['X-CSRF-TOKEN'] = state.csrfToken;
        const res = await fetch('/api/workspaces', {
          method: 'POST',
          credentials: 'same-origin',
          headers,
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

  function buildImportTree(parsed, onSelectionChange) {
    const sourceLists = Array.isArray(parsed.lists)
      ? parsed.lists.slice().sort(function (a, b) { return (a.sortOrder || 0) - (b.sortOrder || 0); })
      : [];
    const sourceTasks = Array.isArray(parsed.tasks) ? parsed.tasks : [];

    const tasksByListId = new Map();
    sourceLists.forEach(function (list) { tasksByListId.set(list.id, []); });
    const orphanTasks = [];
    sourceTasks.forEach(function (task) {
      if (tasksByListId.has(task.taskListId)) {
        tasksByListId.get(task.taskListId).push(task);
      } else {
        orphanTasks.push(task);
      }
    });

    const groups = sourceLists.map(function (list) {
      return {
        isOrphan: false,
        list: list,
        name: list.name || 'Untitled list',
        tasks: tasksByListId.get(list.id) || []
      };
    });
    if (orphanTasks.length > 0) {
      groups.push({
        isOrphan: true,
        list: null,
        name: '(Other tasks)',
        tasks: orphanTasks
      });
    }

    const wrap = document.createElement('div');
    wrap.className = 'import-tree-wrap';

    const toolbar = document.createElement('div');
    toolbar.className = 'import-tree-toolbar';

    const btnGroup = document.createElement('div');
    btnGroup.className = 'import-tree-toolbar-actions';

    const selectAllBtn = document.createElement('button');
    selectAllBtn.type = 'button';
    selectAllBtn.className = 'web-shell-btn-secondary';
    selectAllBtn.textContent = 'Select all';

    const selectNoneBtn = document.createElement('button');
    selectNoneBtn.type = 'button';
    selectNoneBtn.className = 'web-shell-btn-secondary';
    selectNoneBtn.textContent = 'Select none';

    btnGroup.append(selectAllBtn, selectNoneBtn);

    const counterEl = document.createElement('span');
    counterEl.className = 'import-tree-counter';
    toolbar.append(btnGroup, counterEl);

    const tree = document.createElement('div');
    tree.className = 'import-tree';

    const groupEntries = [];

    function getSelectionSummary() {
      let selectedLists = 0;
      let totalLists = 0;
      let selectedTasks = 0;
      let totalTasks = 0;
      groupEntries.forEach(function (entry) {
        if (!entry.isOrphan) {
          totalLists++;
          if (entry.listCheckbox.checked || entry.taskEntries.some(function (t) { return t.checkbox.checked; })) {
            selectedLists++;
          }
        }
        entry.taskEntries.forEach(function (t) {
          totalTasks++;
          if (t.checkbox.checked) selectedTasks++;
        });
      });
      return { selectedLists, totalLists, selectedTasks, totalTasks };
    }

    function syncGroup(entry) {
      const total = entry.taskEntries.length;
      const checkedCount = entry.taskEntries.filter(function (t) { return t.checkbox.checked; }).length;
      if (total > 0) {
        entry.listCheckbox.checked = checkedCount === total;
        entry.listCheckbox.indeterminate = checkedCount > 0 && checkedCount < total;
        entry.countBadge.textContent = `${checkedCount}/${total}`;
      } else {
        entry.listCheckbox.indeterminate = false;
        entry.countBadge.textContent = '0';
      }
    }

    function notify() {
      const summary = getSelectionSummary();
      counterEl.textContent = `Selected: ${summary.selectedTasks} of ${summary.totalTasks} task${summary.totalTasks === 1 ? '' : 's'} in ${summary.selectedLists} of ${summary.totalLists} list${summary.totalLists === 1 ? '' : 's'}`;
      if (typeof onSelectionChange === 'function') {
        onSelectionChange(summary);
      }
    }

    if (groups.length === 0) {
      const empty = document.createElement('p');
      empty.className = 'web-shell-modal-desc';
      empty.style.margin = '8px 0';
      empty.textContent = 'No lists or tasks found in this export.';
      tree.appendChild(empty);
    } else {
      groups.forEach(function (group) {
        const details = document.createElement('details');
        details.className = 'import-tree-list';
        details.open = true;

        const summary = document.createElement('summary');
        const listCheckbox = document.createElement('input');
        listCheckbox.type = 'checkbox';
        listCheckbox.checked = true;
        listCheckbox.addEventListener('click', function (e) { e.stopPropagation(); });

        const listName = document.createElement('span');
        listName.className = 'import-tree-list-name';
        listName.textContent = group.name;

        const countBadge = document.createElement('span');
        countBadge.className = 'import-tree-count';

        summary.append(listCheckbox, listName, countBadge);
        details.appendChild(summary);

        const taskListEl = document.createElement('div');
        taskListEl.className = 'import-tree-tasks';
        const taskEntries = [];

        group.tasks.forEach(function (task) {
          const row = document.createElement('label');
          row.className = 'import-tree-task';

          const cb = document.createElement('input');
          cb.type = 'checkbox';
          cb.checked = true;

          const title = document.createElement('span');
          title.className = 'import-tree-task-title';
          title.textContent = (task.title || 'Untitled task').trim();

          row.append(cb, title);

          if (task.deletedAt) {
            const tag = document.createElement('span');
            tag.className = 'import-tree-tag';
            tag.textContent = 'Trash';
            row.appendChild(tag);
          } else if (task.completedAt) {
            const tag = document.createElement('span');
            tag.className = 'import-tree-tag';
            tag.textContent = 'Completed';
            row.appendChild(tag);
          } else if (task.cancelledAt) {
            const tag = document.createElement('span');
            tag.className = 'import-tree-tag';
            tag.textContent = 'Cancelled';
            row.appendChild(tag);
          }

          taskListEl.appendChild(row);
          taskEntries.push({ task, checkbox: cb });
        });

        details.appendChild(taskListEl);
        tree.appendChild(details);

        const entry = {
          isOrphan: group.isOrphan,
          list: group.list,
          listCheckbox,
          countBadge,
          taskEntries
        };
        groupEntries.push(entry);

        listCheckbox.addEventListener('change', function () {
          const checked = listCheckbox.checked;
          entry.taskEntries.forEach(function (t) { t.checkbox.checked = checked; });
          syncGroup(entry);
          notify();
        });

        entry.taskEntries.forEach(function (t) {
          t.checkbox.addEventListener('change', function () {
            syncGroup(entry);
            notify();
          });
        });

        syncGroup(entry);
      });
    }

    selectAllBtn.addEventListener('click', function () {
      groupEntries.forEach(function (entry) {
        entry.listCheckbox.checked = true;
        entry.taskEntries.forEach(function (t) { t.checkbox.checked = true; });
        syncGroup(entry);
      });
      notify();
    });

    selectNoneBtn.addEventListener('click', function () {
      groupEntries.forEach(function (entry) {
        entry.listCheckbox.checked = false;
        entry.taskEntries.forEach(function (t) { t.checkbox.checked = false; });
        syncGroup(entry);
      });
      notify();
    });

    notify();
    wrap.append(toolbar, tree);

    return {
      element: wrap,
      getSelectionSummary,
      buildFilteredDocument: function () {
        const selectedTaskIds = new Set();
        const filteredTasks = [];
        const filteredLists = [];

        groupEntries.forEach(function (entry) {
          const chosenTasks = entry.taskEntries.filter(function (t) { return t.checkbox.checked; });
          if (!entry.isOrphan && (entry.listCheckbox.checked || chosenTasks.length > 0)) {
            filteredLists.push(entry.list);
          }
          chosenTasks.forEach(function (t) {
            selectedTaskIds.add(t.task.id);
            filteredTasks.push(t.task);
          });
        });

        const filteredRelations = Array.isArray(parsed.relations)
          ? parsed.relations.filter(function (r) {
              return selectedTaskIds.has(r.sourceTaskId) && selectedTaskIds.has(r.targetTaskId);
            })
          : [];

        return Object.assign({}, parsed, {
          lists: filteredLists,
          tasks: filteredTasks,
          relations: filteredRelations
        });
      }
    };
  }

  function openJsonImportDialog({ parsed, fileName, targetMode, triggerEl, onImported }) {
    const taskCount = Array.isArray(parsed.tasks) ? parsed.tasks.length : 0;
    const listCount = Array.isArray(parsed.lists) ? parsed.lists.length : 0;
    const summaryText = `Select the lists and tasks to import from ${fileName || 'export.json'} (export v1: ${taskCount} task${taskCount === 1 ? '' : 's'} across ${listCount} list${listCount === 1 ? '' : 's'}). Binary attachments and images are not included.`;
    const isNew = targetMode === 'new';

    let nameInput;
    let treeApi;

    openWebModal({
      title: isNew ? 'Import workspace from JSON' : 'Import JSON into workspace',
      triggerEl,
      wide: true,
      submitLabel: isNew ? 'Import workspace' : 'Import into workspace',
      buildBody: function ({ body, submitBtn }) {
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = summaryText;
        body.append(desc);

        if (isNew) {
          nameInput = document.createElement('input');
          nameInput.type = 'text';
          nameInput.placeholder = 'e.g. Imported Team';
          nameInput.maxLength = 120;
          nameInput.required = true;
          if (parsed.workspace && typeof parsed.workspace.name === 'string') {
            nameInput.value = parsed.workspace.name.trim().slice(0, 120);
          }
          body.append(makeField('ws-import-name', 'New workspace name', nameInput));
        }

        treeApi = buildImportTree(parsed, function (summary) {
          submitBtn.disabled = summary.selectedLists === 0 && summary.selectedTasks === 0;
        });
        body.append(treeApi.element);
        return isNew ? nameInput : null;
      },
      onSubmit: async function ({ showError, close }) {
        const filtered = treeApi.buildFilteredDocument();
        if (filtered.lists.length === 0 && filtered.tasks.length === 0) {
          showError('Select at least one list or task to import.');
          return;
        }

        if (isNew) {
          const name = nameInput.value.trim();
          if (!name) {
            showError('Please enter a workspace name.');
            nameInput.focus();
            return;
          }
          const headers = { 'Content-Type': 'application/json' };
          if (state.csrfToken) headers['X-CSRF-TOKEN'] = state.csrfToken;
          const res = await fetch('/api/workspaces/import', {
            method: 'POST',
            credentials: 'same-origin',
            headers,
            body: JSON.stringify({ name, data: filtered })
          });
          const data = await res.json().catch(function () { return {}; });
          if (!res.ok) {
            showError(data.message || 'Could not import workspace.');
            return;
          }
          await fetch(`/api/workspaces/${encodeURIComponent(data.id)}/select`, {
            method: 'POST',
            credentials: 'same-origin'
          });
          window.location.reload();
          return;
        }

        const headers = { 'Content-Type': 'application/json' };
        if (state.csrfToken) headers['X-CSRF-TOKEN'] = state.csrfToken;
        if (state.activeWorkspaceId) headers['X-Workspace-Id'] = state.activeWorkspaceId;
        const res = await fetch('/api/workspaces/import-current', {
          method: 'POST',
          credentials: 'same-origin',
          headers,
          body: JSON.stringify({ data: filtered })
        });
        const data = await res.json().catch(function () { return {}; });
        if (!res.ok) {
          showError(data.message || 'Could not import JSON.');
          return;
        }
        close();
        if (typeof onImported === 'function') {
          await onImported(data);
        } else {
          window.location.reload();
        }
      }
    });
  }

  state.openJsonImportDialog = openJsonImportDialog;

  async function openJsonExportDialog(triggerEl) {
    if (triggerEl) triggerEl.disabled = true;
    let parsed;
    try {
      const headers = {};
      if (state.activeWorkspaceId) headers['X-Workspace-Id'] = state.activeWorkspaceId;
      const res = await fetch('/api/workspaces/export', {
        method: 'GET',
        credentials: 'same-origin',
        headers
      });
      if (!res.ok) {
        const err = await res.json().catch(function () { return {}; });
        throw new Error(err.message || 'Could not load workspace export.');
      }
      parsed = await res.json();
    } catch (err) {
      openWebModal({
        title: 'Export JSON',
        triggerEl,
        buildBody: function ({ showError, close, setFooter }) {
          showError(err && err.message ? err.message : 'Could not load workspace export.');
          const closeBtn = document.createElement('button');
          closeBtn.type = 'button';
          closeBtn.className = 'web-shell-btn-primary';
          closeBtn.textContent = 'Close';
          closeBtn.addEventListener('click', close);
          setFooter([closeBtn]);
        }
      });
      return;
    } finally {
      if (triggerEl) triggerEl.disabled = false;
    }

    const currentViewInfo = typeof state.getCurrentViewExportInfo === 'function'
      ? state.getCurrentViewExportInfo()
      : null;
    const hasCurrentView = !!(currentViewInfo && Array.isArray(currentViewInfo.taskIds));
    const currentViewIdSet = hasCurrentView ? new Set(currentViewInfo.taskIds) : null;

    let scopeMode = 'all';
    let statusMode = 'active';
    let treeApi;

    function buildScopedExportSource() {
      const sourceTasks = Array.isArray(parsed.tasks) ? parsed.tasks : [];
      const sourceLists = Array.isArray(parsed.lists) ? parsed.lists : [];

      const filteredTasks = sourceTasks.filter(function (task) {
        if (scopeMode === 'current' && currentViewIdSet && !currentViewIdSet.has(task.id)) {
          return false;
        }
        if (statusMode === 'active' && (task.deletedAt || task.completedAt || task.cancelledAt)) {
          return false;
        }
        return true;
      });

      let filteredLists;
      if (scopeMode === 'all' && statusMode === 'all') {
        filteredLists = sourceLists;
      } else {
        const listIdsWithTasks = new Set(filteredTasks.map(function (t) { return t.taskListId; }));
        filteredLists = sourceLists.filter(function (l) { return listIdsWithTasks.has(l.id); });
      }

      const taskIds = new Set(filteredTasks.map(function (t) { return t.id; }));
      const filteredRelations = Array.isArray(parsed.relations)
        ? parsed.relations.filter(function (r) {
            return taskIds.has(r.sourceTaskId) && taskIds.has(r.targetTaskId);
          })
        : [];

      return Object.assign({}, parsed, {
        lists: filteredLists,
        tasks: filteredTasks,
        relations: filteredRelations
      });
    }

    function makeSegmentedFilter(labelText, options, initialValue, onChange) {
      const group = document.createElement('div');
      group.className = 'export-filter-group';

      const label = document.createElement('span');
      label.className = 'export-filter-label';
      label.textContent = labelText;

      const control = document.createElement('div');
      control.className = 'preferences-segmented-control';
      control.setAttribute('role', 'group');
      control.setAttribute('aria-label', labelText);

      const buttons = [];
      options.forEach(function (opt) {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'preference-choice';
        btn.textContent = opt.label;
        btn.disabled = !!opt.disabled;
        if (opt.title) btn.title = opt.title;
        const isSelected = opt.value === initialValue;
        btn.classList.toggle('is-selected', isSelected);
        btn.setAttribute('aria-pressed', String(isSelected));
        btn.addEventListener('click', function () {
          if (btn.disabled) return;
          buttons.forEach(function (b) {
            const active = b === btn;
            b.classList.toggle('is-selected', active);
            b.setAttribute('aria-pressed', String(active));
          });
          onChange(opt.value);
        });
        buttons.push(btn);
        control.appendChild(btn);
      });

      group.append(label, control);
      return group;
    }

    openWebModal({
      title: 'Export workspace to JSON',
      triggerEl,
      wide: true,
      submitLabel: 'Download JSON',
      buildBody: function ({ body, submitBtn }) {
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = `Export v${parsed.exportVersion || 1}. Choose which tasks to include below. Binary attachments and images are not included.`;

        const filterBar = document.createElement('div');
        filterBar.className = 'export-filter-bar';

        const treeHost = document.createElement('div');
        treeHost.className = 'import-tree-host';

        function renderTree() {
          treeHost.innerHTML = '';
          treeApi = buildImportTree(buildScopedExportSource(), function (summary) {
            submitBtn.disabled = summary.selectedLists === 0 && summary.selectedTasks === 0;
          });
          treeHost.appendChild(treeApi.element);
        }

        const scopeFilter = makeSegmentedFilter(
          'Scope',
          [
            { value: 'all', label: 'All' },
            {
              value: 'current',
              label: 'Current view',
              disabled: !hasCurrentView,
              title: hasCurrentView ? `Tasks visible in ${currentViewInfo.viewLabel}` : 'Current view is unavailable'
            }
          ],
          scopeMode,
          function (value) {
            scopeMode = value;
            renderTree();
          }
        );

        const statusFilter = makeSegmentedFilter(
          'Status',
          [
            { value: 'active', label: 'Only active' },
            { value: 'all', label: 'All' }
          ],
          statusMode,
          function (value) {
            statusMode = value;
            renderTree();
          }
        );

        filterBar.append(scopeFilter, statusFilter);
        renderTree();
        body.append(desc, filterBar, treeHost);
      },
      onSubmit: async function ({ showError, close }) {
        const filtered = treeApi.buildFilteredDocument();
        if (filtered.lists.length === 0 && filtered.tasks.length === 0) {
          showError('Select at least one list or task to export.');
          return;
        }
        const slug = (parsed.workspace && parsed.workspace.slug) ? parsed.workspace.slug : 'workspace';
        const now = new Date();
        const pad = function (n) { return String(n).padStart(2, '0'); };
        const stamp = `${now.getUTCFullYear()}${pad(now.getUTCMonth() + 1)}${pad(now.getUTCDate())}`;
        const fileName = `ligare-${slug}-${stamp}.json`;

        const blob = new Blob([JSON.stringify(filtered, null, 2)], { type: 'application/json' });
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        link.remove();
        URL.revokeObjectURL(url);
        close();
      }
    });
  }

  function startWorkspaceJsonImport(triggerEl) {
    let fileInput = document.getElementById('okf-workspace-import-file');
    if (!fileInput) {
      fileInput = document.createElement('input');
      fileInput.id = 'okf-workspace-import-file';
      fileInput.type = 'file';
      fileInput.accept = '.json,application/json';
      fileInput.hidden = true;
      document.body.appendChild(fileInput);
    }

    fileInput.onchange = async function () {
      const file = fileInput.files && fileInput.files[0];
      if (!file) return;

      let parsed = null;
      let parseError = '';
      try {
        parsed = JSON.parse(await file.text());
        if (!parsed || typeof parsed !== 'object' || parsed.exportVersion !== 1) {
          const found = parsed && typeof parsed === 'object' && 'exportVersion' in parsed
            ? parsed.exportVersion
            : 'missing';
          parseError = `Unsupported export version (${found}). Expected exportVersion: 1.`;
        }
      } catch {
        parseError = 'Could not read file as valid JSON.';
      }

      if (parseError) {
        openWebModal({
          title: 'Import JSON',
          triggerEl,
          buildBody: function ({ showError, close, setFooter }) {
            showError(parseError);
            const retryBtn = document.createElement('button');
            retryBtn.type = 'button';
            retryBtn.className = 'web-shell-btn-secondary';
            retryBtn.textContent = 'Choose another file';
            retryBtn.addEventListener('click', function () {
              close();
              startWorkspaceJsonImport(triggerEl);
            });
            const closeBtn = document.createElement('button');
            closeBtn.type = 'button';
            closeBtn.className = 'web-shell-btn-primary';
            closeBtn.textContent = 'Close';
            closeBtn.addEventListener('click', close);
            setFooter([retryBtn, closeBtn]);
          }
        });
        return;
      }

      openJsonImportDialog({
        parsed,
        fileName: file.name,
        targetMode: state.isPersonalMode ? 'current' : 'new',
        triggerEl
      });
    };

    fileInput.value = '';
    fileInput.click();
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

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
    state.canInviteUsers = !!data.canInviteUsers;
    state.emailStatus = data.emailStatus;
    state.canBrowseUsers = !!data.canBrowseUsers;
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

  async function selectWorkspace(id) {
    const response = await fetch(`/api/workspaces/${encodeURIComponent(id)}/select`, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'X-CSRF-TOKEN': state.csrfToken }
    });
    if (!response.ok) throw new Error('Could not switch workspace. Please try again.');
    window.location.reload();
  }

  function renderWebShellBar() {
    if (document.getElementById('okf-web-shell-bar')) return;

    const bar = document.createElement('div');
    bar.id = 'okf-web-shell-bar';
    bar.setAttribute('role', 'navigation');
    bar.setAttribute('aria-label', 'Workspace and account');

    let expanded;
    function collapse() {
      if (!expanded) return;
      expanded.panel.hidden = true;
      expanded.trigger.setAttribute('aria-expanded', 'false');
      expanded = null;
    }

    function disclosure(id, label) {
      const group = document.createElement('div');
      group.className = 'shell-group';
      const panel = document.createElement('div');
      panel.className = 'shell-panel';
      panel.id = 'shell-' + id + '-panel';
      panel.hidden = true;
      const trigger = makeBtn(label, function () {
        const opening = panel.hidden;
        collapse();
        if (opening) {
          panel.hidden = false;
          trigger.setAttribute('aria-expanded', 'true');
          expanded = { group, trigger, panel };
        }
      });
      trigger.id = 'shell-' + id;
      trigger.setAttribute('aria-expanded', 'false');
      trigger.setAttribute('aria-controls', panel.id);
      group.append(trigger, panel);
      bar.appendChild(group);
      return function (name, action) {
        const button = makeBtn(name, function () {
          collapse();
          trigger.focus();
          action(trigger);
        });
        panel.appendChild(button);
        return button;
      };
    }

    function dismissOutside(event) {
      if (expanded && !expanded.group.contains(event.target)) collapse();
    }
    document.addEventListener('pointerdown', dismissOutside);
    document.addEventListener('focusin', dismissOutside);
    document.addEventListener('keydown', function (event) {
      if (expanded && event.key === 'Escape') {
        event.stopPropagation();
        expanded.trigger.focus();
        collapse();
      }
    }, true);

    if (!state.isPersonalMode) {
      const label = document.createElement('label');
      label.htmlFor = 'okf-workspace-select';
      label.textContent = 'Workspace';
      bar.appendChild(label);

      const select = document.createElement('select');
      select.id = 'okf-workspace-select';
      select.setAttribute('aria-label', 'Switch workspace');
      state.workspaces.forEach(function (ws) {
        const option = new Option(ws.name + (ws.isPersonal ? ` (Personal · ${ws.role})` : ` (${ws.role})`), ws.id);
        option.selected = ws.id === state.activeWorkspaceId;
        select.appendChild(option);
      });
      select.addEventListener('change', async function () {
        const wsId = select.value;
        select.value = state.activeWorkspaceId;
        select.disabled = true;
        try {
          if (state.allowContextSwitch && !await state.allowContextSwitch()) return;
          await selectWorkspace(wsId);
        } catch {
          state.reportError?.('Could not switch workspace. Please try again.');
        } finally {
          select.disabled = false;
        }
      });
      const create = makeBtn('New workspace', async function () {
        if (!state.allowContextSwitch || await state.allowContextSwitch()) openNewWorkspaceModal(create);
      });
      bar.append(select, create);
      if (state.activeRole === 'Owner' || state.user.isSystemAdmin) {
        const invite = makeBtn('Invite', () => openInviteModal(invite));
        bar.appendChild(invite);
      }
    } else {
      bar.append('Personal workspace');
    }

    const data = disclosure('data', 'Data');
    data('Import JSON', async function (trigger) {
      if (!state.allowContextSwitch || await state.allowContextSwitch()) startWorkspaceJsonImport(trigger);
    });
    data('Export JSON', openJsonExportDialog);
    const report = data('Export tasks', trigger => state.openTaskExportDialog(trigger));
    report.id = 'shell-export-tasks';
    report.hidden = true;

    const account = disclosure('account', state.user.displayName || state.user.email);
    account('Profile', openProfileModal);
    if (state.canInviteUsers) account('Invite to Ligare', trigger => openInviteModal(trigger, true));
    account('MCP Tokens', openMcpTokenModal);
    account('Sign out', async function () {
      if (state.allowContextSwitch && !await state.allowContextSwitch()) return;
      try {
        const response = await fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin' });
        if (!response.ok) throw new Error();
        window.location.href = '/login.html';
      } catch {
        state.reportError?.('Could not sign out. Please try again.');
      }
    });

    document.body.insertBefore(bar, document.body.firstChild);
  }

  function renderDemoWarningBar() {
    const existing = document.getElementById('okf-demo-warning-bar');
    if (existing) existing.remove();

    const demo = state.demo;
    if (!demo || !demo.enabled) return;

    const userDate = formatDemoUtc(demo.userExpiresUtc);
    const wsDate = formatDemoUtc(demo.activeWorkspaceExpiresUtc);
    let message = '';

    if (!demo.isExempt && !userDate) {
      message = wsDate
        ? `Demo warning: This workspace will be permanently deleted on ${wsDate} (follows owner).`
        : 'Demo warning: Account and workspace data may be deleted. Keep a backup.';
    } else if (!demo.isExempt) {
      if (!demo.activeWorkspaceExpiresUtc) {
        message = `Demo warning: Your account will be permanently deleted on ${userDate}. This workspace is owned by a System Admin and does not expire.`;
      } else if (demo.activeWorkspaceExpiresUtc === demo.userExpiresUtc) {
        message = `Demo warning: Your account and this workspace will be permanently deleted on ${userDate}.`;
      } else {
        message = `Demo warning: Your account will be permanently deleted on ${userDate} · This workspace will be permanently deleted on ${wsDate} (follows owner).`;
      }
    } else if (demo.activeWorkspaceExpiresUtc) {
      message = `Demo warning: This workspace will be permanently deleted on ${wsDate} (follows owner). Your System Admin account is exempt.`;
    } else {
      message = 'Demo mode: Your System Admin account is exempt from automatic deletion. Other users and their workspaces may expire.';
    }

    const warnBar = document.createElement('div');
    warnBar.id = 'okf-demo-warning-bar';
    warnBar.classList.add('is-blinking');
    warnBar.setAttribute('role', 'alert');
    const warningText = document.createElement('span');
    warningText.textContent = message;
    warnBar.appendChild(warningText);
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
        await selectWorkspace(data.id);
      }
    });
  }

  function buildTaskTree(parsed, onSelectionChange, excluded = new Set()) {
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
    counterEl.setAttribute('aria-live', 'polite');
    counterEl.className = 'import-tree-counter';
    toolbar.append(btnGroup, counterEl);

    const tree = document.createElement('div');
    tree.className = 'import-tree';

    const groupEntries = [];

    function getSelectionSummary() {
      let selectedLists = 0;
      let totalLists = 0;
      const ids = new Set();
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
          if (t.checkbox.checked) ids.add(t.task.id);
        });
      });
      return { selectedLists, totalLists, selectedTasks: ids.size, totalTasks, ids };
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
      empty.textContent = 'No lists or tasks match this selection.';
      tree.appendChild(empty);
    } else {
      groups.forEach(function (group) {
        const details = document.createElement('details');
        details.className = 'import-tree-list';
        details.open = true;

        const summary = document.createElement('summary');
        const listCheckbox = document.createElement('input');
        listCheckbox.type = 'checkbox';
        listCheckbox.setAttribute('aria-label', group.name);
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
          cb.checked = !excluded.has(task.id);

          const title = document.createElement('span');
          title.className = 'import-tree-task-title';
          title.textContent = (task.title || 'Untitled task').trim();

          row.append(cb, title);

          if (task.deletedAt) {
            const tag = document.createElement('span');
            tag.className = 'import-tree-tag';
            tag.textContent = 'Trash';
            row.appendChild(tag);
          } else if (task.completedAt || task.taskStatusCode === 'COMPLETED') {
            const tag = document.createElement('span');
            tag.className = 'import-tree-tag';
            tag.textContent = 'Completed';
            row.appendChild(tag);
          } else if (task.cancelledAt || task.taskStatusCode === 'CANCELLED') {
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

        treeApi = buildTaskTree(parsed, function (summary) {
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
          await selectWorkspace(data.id);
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

  state.mountTaskPicker = function (host, parsed, { report = false }, onChange) {
    const currentViewInfo = typeof state.getCurrentViewExportInfo === 'function'
      ? state.getCurrentViewExportInfo()
      : null;
    const hasCurrentView = !!(currentViewInfo && Array.isArray(currentViewInfo.taskIds));
    const currentOrder = new Map((currentViewInfo?.taskIds || []).map((id, index) => [id, index]));

    const excluded = new Set();
    let scopeMode = report ? 'current' : 'all';
    let statusMode = report ? 'all' : 'active';
    let treeApi;

    function buildScopedExportSource() {
      const sourceTasks = Array.isArray(parsed.tasks) ? parsed.tasks : [];
      const sourceLists = Array.isArray(parsed.lists) ? parsed.lists : [];

      const filteredTasks = sourceTasks.filter(function (task) {
        if (scopeMode === 'current' && !currentOrder.has(task.id)) {
          return false;
        }
        if (statusMode === 'active' && (task.deletedAt || task.completedAt || task.cancelledAt || task.taskStatusCode === 'COMPLETED' || task.taskStatusCode === 'CANCELLED')) {
          return false;
        }
        return true;
      });

      if (report && scopeMode === 'current') {
        filteredTasks.sort((a, b) => currentOrder.get(a.id) - currentOrder.get(b.id));
      }

      let filteredLists;
      if (!report && scopeMode === 'all' && statusMode === 'all') {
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
          if (btn.disabled || btn.getAttribute('aria-pressed') === 'true') return;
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

    const filterBar = document.createElement('div');
    filterBar.className = 'export-filter-bar';

    const treeHost = document.createElement('div');
    treeHost.className = 'import-tree-host';

    function renderTree() {
      treeHost.innerHTML = '';
      const source = buildScopedExportSource();
      treeApi = buildTaskTree(source, function (summary) {
        // Remember explicit exclusions even when a filter temporarily hides them.
        for (const task of source.tasks) {
          if (summary.ids.has(task.id)) excluded.delete(task.id);
          else excluded.add(task.id);
        }
        onChange(summary, scopeMode, report ? source.tasks.filter(task => summary.ids.has(task.id)) : null);
      }, excluded);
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
    host.append(filterBar, treeHost);
    return { buildFilteredDocument: () => treeApi.buildFilteredDocument() };
  };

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

    let treeApi;
    openWebModal({
      title: 'Export workspace to JSON',
      triggerEl,
      wide: true,
      submitLabel: 'Download JSON',
      buildBody: function ({ body, submitBtn }) {
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        desc.textContent = `Export v${parsed.exportVersion || 1}. Choose which tasks to include below. Binary attachments and images are not included.`;

        body.appendChild(desc);
        treeApi = state.mountTaskPicker(body, parsed, {}, function (summary) {
          submitBtn.disabled = summary.selectedLists === 0 && summary.selectedTasks === 0;
        });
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

  function openProfileModal(triggerEl) {
    const name = document.createElement('input');
    name.type = 'text';
    name.autocomplete = 'name';
    name.maxLength = 200;
    name.required = true;
    name.value = state.user.displayName || '';
    openWebModal({
      title: 'Profile',
      triggerEl,
      submitLabel: 'Save name',
      buildBody: function ({ body }) {
        const email = document.createElement('input');
        email.type = 'email';
        email.value = state.user.email;
        email.readOnly = true;
        const hint = document.createElement('p');
        hint.className = 'web-shell-modal-desc';
        hint.id = 'profile-name-help';
        hint.textContent = 'This name appears across your workspaces. Signing in with Google or Microsoft will keep the name you save here.';
        name.setAttribute('aria-describedby', hint.id);
        body.append(makeField('profile-display-name', 'Display name', name), hint,
          makeField('profile-email', 'Sign-in email', email));
        if (state.emailStatus === 'disabled' || state.emailStatus === 'incomplete') {
          const note = document.createElement('p');
          note.className = 'web-shell-modal-desc';
          note.textContent = 'Password recovery is unavailable because email is not configured.';
          body.append(note);
        }
        return name;
      },
      onSubmit: async function ({ showError, close }) {
        const displayName = name.value.trim();
        if (!displayName) {
          showError('Enter your display name.');
          name.focus();
          return;
        }
        const response = await fetch('/api/auth/profile', {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': state.csrfToken },
          body: JSON.stringify({ displayName })
        });
        const data = await response.json().catch(() => ({}));
        if (!response.ok || !data.displayName) {
          showError(data.message || 'Could not save your name. Please try again.');
          return;
        }
        state.user.displayName = data.displayName;
        triggerEl.textContent = data.displayName;
        close();
      }
    });
  }

  function buildMemberPicker(panel, workspacePath) {
    const search = document.createElement('input');
    search.type = 'search';
    search.maxLength = 256;
    search.placeholder = 'Search by name or email';
    const results = document.createElement('div');
    results.className = 'ws-invite-results';
    results.setAttribute('role', 'radiogroup');
    results.setAttribute('aria-label', 'Registered users');
    const status = document.createElement('p');
    status.className = 'web-shell-modal-desc';
    status.setAttribute('role', 'status');
    panel.append(makeField('ws-invite-search', 'Find a registered user', search), status, results);

    let timer;
    let version = 0;
    async function load(current) {
      if (!panel.isConnected || panel.hidden) return;
      try {
        const res = await fetch(workspacePath + '/member-candidates?q=' + encodeURIComponent(search.value.trim()));
        if (!res.ok) throw new Error(res.status === 403
          ? 'Directory access is restricted. Refresh the page to update your permissions.'
          : 'Could not load users. Try searching again.');
        const users = await res.json();
        if (version !== current) return;
        status.textContent = users.length === 0 ? 'No matching users outside this workspace.'
          : users.length === 20 ? 'Showing the first 20 results. Refine your search to see others.'
          : 'Select a person to add immediately. No invitation link is needed.';
        for (const user of users) {
          const label = document.createElement('label');
          const radio = document.createElement('input');
          radio.type = 'radio';
          radio.name = 'memberCandidate';
          radio.value = user.id;
          const name = document.createElement('span');
          name.textContent = user.displayName || user.email;
          if (user.displayName && user.displayName !== user.email) {
            const email = document.createElement('small');
            email.textContent = user.email;
            name.append(email);
          }
          label.append(radio, name);
          results.append(label);
        }
      } catch (error) {
        if (version === current) status.textContent = error.message;
      }
    }
    function refresh(delay) {
      clearTimeout(timer);
      results.replaceChildren();
      status.textContent = 'Searching…';
      const current = ++version;
      timer = setTimeout(() => load(current), delay);
    }
    search.addEventListener('input', () => refresh(200));
    return { search, refresh, selected: () => results.querySelector('input:checked') };
  }

  function openInviteModal(triggerEl, accountOnly = false) {
    const workspacePath = '/api/workspaces/' + encodeURIComponent(state.activeWorkspaceId);
    const linkAction = state.emailStatus === 'configured' ? 'Send invitation' : 'Create invite link';
    let direct = !accountOnly && state.canBrowseUsers;
    let picker;
    let nameInput;
    let emailInput;
    let roleSelect;
    openWebModal({
      title: accountOnly ? 'Invite to Ligare' : 'Invite to ' + (state.workspaces.find(ws => ws.id === state.activeWorkspaceId)?.name || 'workspace'),
      triggerEl,
      submitLabel: linkAction,
      buildBody: function ({ body, submitBtn, showError }) {
        emailInput = document.createElement('input');
        emailInput.type = 'email';
        emailInput.placeholder = 'colleague@example.com';
        emailInput.required = true;

        const limit = state.demo?.maxInvitedUsersPerUser;
        if (state.demo?.enabled && Number.isInteger(limit)) {
          const note = document.createElement('p');
          note.className = 'web-shell-modal-desc';
          note.textContent = limit === 0
            ? 'Invitations are disabled on this demo server.'
            : `Demo limit: ${limit} ${limit === 1 ? 'person' : 'people'} across all your workspaces. Repeat invitations to the same email count once.`;
          body.append(note);
        }
        const linkPanel = document.createElement('div');
        linkPanel.className = 'ws-invite-panel';
        if (accountOnly || !state.canInviteUsers) {
          const note = document.createElement('p');
          note.className = 'web-shell-modal-desc';
          note.textContent = accountOnly
            ? 'This link lets someone create an account without joining any of your workspaces.'
            : 'Invite an existing Ligare user. Only system administrators can invite new users.';
          linkPanel.append(note);
        }
        const delivery = document.createElement('p');
        delivery.className = 'web-shell-modal-desc';
        delivery.textContent = state.emailStatus === 'configured'
          ? 'Ligare will email the invitation. You can also copy a private link.'
          : 'Share the link privately. Ligare will not email this invitation.';
        linkPanel.append(delivery);
        linkPanel.append(makeField('ws-invite-email', 'Email address', emailInput));
        if (accountOnly || state.canInviteUsers) {
          nameInput = document.createElement('input');
          nameInput.placeholder = 'Full name for a new account';
          nameInput.maxLength = 200;
          linkPanel.append(makeField('ws-invite-name', 'Display name (optional)', nameInput));
        }
        if (direct) {
          const modes = document.createElement('div');
          modes.className = 'preferences-segmented-control ws-invite-switch';
          modes.setAttribute('role', 'group');
          modes.setAttribute('aria-label', 'Add people');
          const members = document.createElement('div');
          members.className = 'ws-invite-panel';
          body.append(modes, members);
          picker = buildMemberPicker(members, workspacePath);
          function setMode(existing) {
            direct = existing;
            members.hidden = !direct;
            linkPanel.hidden = direct;
            emailInput.disabled = direct;
            if (nameInput) nameInput.disabled = direct;
            picker.search.disabled = !direct;
            showError('');
            submitBtn.textContent = direct ? 'Add to workspace' : linkAction;
            for (const button of modes.children) {
              const active = (button === modes.firstChild) === direct;
              button.classList.toggle('is-selected', active);
              button.setAttribute('aria-pressed', String(active));
            }
            if (direct) picker.refresh(0);
          }
          for (const existing of [true, false]) {
            const button = document.createElement('button');
            button.type = 'button';
            button.className = 'preference-choice';
            button.textContent = existing ? 'Existing user' : state.canInviteUsers ? 'New user' : 'Invite by email';
            button.addEventListener('click', () => {
              if (direct !== existing) setMode(existing);
              (existing ? picker.search : emailInput).focus();
            });
            modes.append(button);
          }
          setMode(true);
        }
        body.append(linkPanel);
        if (accountOnly) return emailInput;
        roleSelect = document.createElement('select');
        ['Editor', 'Viewer', 'Owner'].forEach(function (r) {
          const opt = document.createElement('option');
          opt.value = r;
          opt.textContent = r;
          roleSelect.appendChild(opt);
        });

        const hint = document.createElement('p');
        hint.className = 'web-shell-modal-desc';
        hint.id = 'ws-invite-access';
        hint.setAttribute('aria-live', 'polite');
        roleSelect.setAttribute('aria-describedby', hint.id);
        function describeRole() {
          hint.textContent = {
            Viewer: 'Can read tasks in this workspace.',
            Editor: 'Can read and edit tasks in this workspace.',
            Owner: 'Can edit tasks, invite people and manage workspace access.'
          }[roleSelect.value];
        }
        roleSelect.addEventListener('change', describeRole);
        describeRole();
        body.append(makeField('ws-invite-role', 'Workspace role', roleSelect), hint);
        return direct ? picker.search : emailInput;
      },
      onSubmit: async function ({ body, errorEl, showError, close, setFooter }) {
        if (direct) {
          const selected = picker.selected();
          if (!selected) {
            showError('Select a registered user first.');
            picker.search.focus();
            return;
          }
          const role = roleSelect.value;
          const person = selected.parentElement.innerText.replaceAll('\n', ' ');
          const res = await fetch(workspacePath + '/members', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ userId: selected.value, role })
          });
          if (!res.ok) {
            const data = await res.json().catch(() => ({}));
            showError(data.message || 'Could not add this person. Check your permissions and try again.');
            return;
          }
          const message = document.createElement('p');
          message.textContent = person + ' added as ' + role + '.';
          body.replaceChildren(message);
          const done = document.createElement('button');
          done.type = 'button';
          done.className = 'web-shell-btn-primary';
          done.textContent = 'Done';
          done.onclick = close;
          setFooter([done]);
          done.focus();
          return;
        }
        const email = emailInput.value.trim();
        if (!emailInput.validity.valid) {
          showError('Please enter a valid email address.');
          emailInput.focus();
          return;
        }
        const endpoint = accountOnly ? '/api/invites' : workspacePath + '/invites';
        const res = await fetch(endpoint, {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ email, displayName: nameInput?.value.trim() || undefined, role: roleSelect?.value })
        });
        const data = await res.json().catch(function () { return {}; });
        if (!res.ok) {
          showError(data.message || 'Could not create invite.');
          return;
        }
        const link = `${window.location.origin}/login.html#invite=${encodeURIComponent(data.token)}`;
        body.innerHTML = '';
        const desc = document.createElement('p');
        desc.className = 'web-shell-modal-desc';
        const expires = new Date(data.expiresUtc).toLocaleString();
        desc.textContent = data.delivery === 'sent'
          ? `Invitation emailed to ${email}. The link expires ${expires}.`
          : data.delivery === 'failed'
            ? `Email delivery failed. Try inviting again later or share this private link with ${email}. New local accounts still require email verification.`
            : `Share this invite link privately with ${email}. It expires ${expires}.`;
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

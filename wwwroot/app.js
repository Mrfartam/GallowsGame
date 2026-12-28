(() => {
  'use strict';

  const API = '/api';
  const TOKEN_KEY = 'gallows.accessToken';
  const app = document.getElementById('app');
  const nav = document.getElementById('mainNav');
  const headerRight = document.getElementById('headerRight');
  const modalRoot = document.getElementById('modalRoot');
  const toastRoot = document.getElementById('toastRoot');

  const state = {
    token: localStorage.getItem(TOKEN_KEY),
    user: null,
    authReady: false,
    pendingStreakUpdate: null,
    streakIntroActive: false,
    view: 'daily',
    dailySession: null,
    dailyStats: null,
    room: null,
    roomId: null,
    notices: [],
    noticeTimer: null,
    roomTimer: null,
    expiryTimer: null,
    busy: false,
    keyboardLayout: (navigator.language || '').toLowerCase().startsWith('ru') ? 'ru' : 'en',
    navStack: [],
    adminPage: 1,
    adminKind: 'users',
    adminList: null,
    pendingRoomId: new URLSearchParams(location.search).get('roomId')
  };

  const EN_ROWS = ['QWERTYUIOP', 'ASDFGHJKL', 'ZXCVBNM'];
  const RU_ROWS = ['ЙЦУКЕНГШЩЗХЪ', 'ФЫВАПРОЛДЖЭ', 'ЯЧСМИТЬБЮ'];

  function esc(value) {
    return String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  }

  // Admin-only spoiler protection. The word is already present in the API response;
  // this deliberately controls presentation only and is reset whenever a view is rendered.
  function adminSecretWord(word, extraClass = '') {
    return `<span class="admin-secret ${extraClass}"><span class="admin-secret-value" data-secret-value="${esc(word)}">••••••••</span><button class="admin-secret-toggle" type="button" data-secret-toggle aria-label="Показать загаданное слово" title="Показать слово"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12Z"/><circle cx="12" cy="12" r="3"/></svg></button></span>`;
  }

  function bindAdminSecretToggles(root = app) {
    root.querySelectorAll('[data-secret-toggle]').forEach(button => {
      button.addEventListener('click', event => {
        event.preventDefault();
        event.stopPropagation();
        const wrapper = button.closest('.admin-secret');
        const value = wrapper?.querySelector('[data-secret-value]');
        if (!value) return;
        const revealed = wrapper.classList.toggle('is-revealed');
        value.textContent = revealed ? value.dataset.secretValue : '••••••••';
        button.setAttribute('aria-label', revealed ? 'Скрыть загаданное слово' : 'Показать загаданное слово');
        button.title = revealed ? 'Скрыть слово' : 'Показать слово';
        button.innerHTML = revealed
          ? '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 3l18 18M10.6 10.6a2 2 0 0 0 2.8 2.8M9.9 5.2A10.8 10.8 0 0 1 12 5c6.4 0 10 7 10 7a15.7 15.7 0 0 1-3.1 3.8M6.2 6.2C3.5 8 2 12 2 12s3.6 7 10 7a10.7 10.7 0 0 0 4-.8"/></svg>'
          : '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12Z"/><circle cx="12" cy="12" r="3"/></svg>';
      });
    });
  }

  function decodeJwt(token) {
    try {
      const payload = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
      return JSON.parse(decodeURIComponent(Array.from(atob(payload), ch => '%' + ch.charCodeAt(0).toString(16).padStart(2, '0')).join('')));
    } catch { return null; }
  }

  function setRootUrl() {
    if (location.pathname !== '/' || location.search) history.replaceState({}, '', '/');
  }

  async function detectKeyboardLayout() {
    if (isTouchDevice() || !navigator.keyboard?.getLayoutMap) return;
    try {
      const map = await navigator.keyboard.getLayoutMap();
      const q = (map.get('KeyQ') || '').toLocaleLowerCase('ru-RU');
      const a = (map.get('KeyA') || '').toLocaleLowerCase('ru-RU');
      if (q === 'й' || a === 'ф') state.keyboardLayout = 'ru';
      else if (q === 'q' || q) state.keyboardLayout = 'en';
    } catch { /* LayoutMap доступен не во всех браузерах. */ }
  }

  function syncKeyboardLayoutFromKey(key) {
    if (!key || key.length !== 1) return false;
    const nextLayout = /[А-Яа-яЁё]/u.test(key) ? 'ru' : /[A-Za-z]/u.test(key) ? 'en' : null;
    if (!nextLayout || nextLayout === state.keyboardLayout) return false;
    state.keyboardLayout = nextLayout;
    if (state.view === 'daily') renderDailyGame();
    else if (state.view === 'room' && state.room && !state.room.isCreator) renderRoomGame();
    return true;
  }

  function tokenExpired(token) {
    const payload = decodeJwt(token || '');
    return !payload || !payload.exp || payload.exp * 1000 <= Date.now() + 5000;
  }

  function clearToken() {
    if (state.expiryTimer) clearTimeout(state.expiryTimer);
    state.expiryTimer = null;
    state.token = null;
    state.user = null;
    state.authReady = false;
    state.pendingStreakUpdate = null;
    localStorage.removeItem(TOKEN_KEY);
    stopNoticePolling();
    stopRoomPolling();
  }

  function setToken(token) {
    state.token = token;
    localStorage.setItem(TOKEN_KEY, token);
    scheduleTokenExpiry(token);
  }

  function scheduleTokenExpiry(token) {
    if (state.expiryTimer) clearTimeout(state.expiryTimer);
    const payload = decodeJwt(token);
    if (!payload?.exp) return;
    const delay = Math.max(0, Math.min(2147483000, payload.exp * 1000 - Date.now()));
    state.expiryTimer = setTimeout(() => {
      if (state.token !== token) return;
      // Large token lifetimes may exceed the maximum browser timer delay.
      // Re-arm the timer instead of logging the user out prematurely.
      if (payload.exp * 1000 > Date.now() + 250) {
        scheduleTokenExpiry(token);
        return;
      }
      if (state.view === 'room' && state.roomId) state.pendingRoomId = state.roomId;
      clearToken();
      renderAuth('Срок действия авторизации истёк. Войдите снова.');
    }, delay);
  }

  async function api(path, options = {}) {
    const headers = new Headers(options.headers || {});
    if (state.token) headers.set('Authorization', `Bearer ${state.token}`);
    if (options.body && !(options.body instanceof FormData) && !headers.has('Content-Type'))
      headers.set('Content-Type', 'application/json');

    let response;
    try {
      response = await fetch(`${API}${path}`, { ...options, headers });
    } catch {
      throw new Error('Не удалось связаться с сервером. Проверьте подключение и попробуйте ещё раз.');
    }

    captureStreakUpdate(response);
    if (response.status === 204) return null;
    const contentType = response.headers.get('content-type') || '';
    let data = null;
    if (contentType.includes('json')) {
      try { data = await response.json(); } catch { data = null; }
    } else {
      try { data = await response.text(); } catch { data = null; }
    }

    if (!response.ok) {
      const detail = data?.detail || data?.reason || data?.message || data?.title || (typeof data === 'string' ? data : '') || `Ошибка ${response.status}`;
      const error = new Error(detail);
      error.status = response.status;
      error.data = data;
      if (response.status === 403 && (data?.isBanned || data?.reason || /заблокирован/i.test(detail))) {
        error.isBanned = true;
        clearToken();
        renderBanned(data?.reason || data?.detail || detail);
      } else if (response.status === 401 && state.token) {
        if (state.view === 'room' && state.roomId) state.pendingRoomId = state.roomId;
        clearToken();
        renderAuth('Срок действия авторизации истёк. Войдите снова.');
      }
      throw error;
    }
    return data;
  }

  function captureStreakUpdate(response) {
    if (response.headers.get('X-Streak-Updated') !== 'true') return;
    const previous = Number(response.headers.get('X-Streak-Previous'));
    const current = Number(response.headers.get('X-Streak-Current'));
    if (!Number.isFinite(previous) || !Number.isFinite(current)) return;

    const update = { previous, current, updated: true, reason: 'day-boundary' };
    state.pendingStreakUpdate = update;
    if (state.user) {
      state.user.dayOfStreak = current;
      updateStreakIndicator();
    }

    if (state.authReady) {
      state.pendingStreakUpdate = null;
      void playStreakIntro(update);
    }
  }

  function updateStreakIndicator() {
    const indicator = document.getElementById('streakIndicator');
    if (!indicator || !state.user) return;
    const days = Math.max(0, Number(state.user.dayOfStreak) || 0);
    indicator.innerHTML = `<span class="streak-flame" aria-hidden="true">🔥</span><strong>${days}</strong><span class="streak-days">дн. подряд</span>`;
    indicator.setAttribute('aria-label', `Серия входов: ${days} дней подряд`);
    indicator.title = `Вы заходите ${days} ${days === 1 ? 'день' : 'дней'} подряд`;
    indicator.hidden = false;
  }

  function playStreakIntro(update) {
    if (state.streakIntroActive) return Promise.resolve();
    state.streakIntroActive = true;

    return new Promise(resolve => {
      const current = Math.max(1, Number(update.current) || 1);
      const previous = Math.max(0, Number(update.previous) || 0);
      const continued = Boolean(update.updated) && previous > 0 && current === previous + 1;
      const newSeries = Boolean(update.updated) && !continued;
      const from = continued ? previous : 0;
      const title = continued ? 'Серия продолжается!' : newSeries ? 'Новая серия!' : 'Рады снова видеть!';
      const message = continued
        ? 'Ещё один день — ещё один шаг к рекорду.'
        : newSeries
          ? 'Заходи каждый день, чтобы не потерять серию.'
          : 'Твоя текущая серия ежедневных посещений.';
      const overlay = document.createElement('div');
      overlay.className = 'streak-intro';
      overlay.innerHTML = `
        <section class="streak-intro-card" role="status" aria-live="polite">
          <div class="streak-intro-flame" aria-hidden="true">🔥</div>
          <h2>${title}</h2>
          <div class="streak-intro-count"><strong id="streakIntroCount">${from}</strong><span>дней подряд</span></div>
          <p>${message}</p>
        </section>`;
      document.body.appendChild(overlay);

      const counter = overlay.querySelector('#streakIntroCount');
      const startedAt = performance.now();
      const duration = 850;
      const animate = now => {
        const progress = Math.min(1, (now - startedAt) / duration);
        const eased = 1 - Math.pow(1 - progress, 3);
        counter.textContent = String(Math.round(from + (current - from) * eased));
        if (progress < 1) requestAnimationFrame(animate);
      };
      requestAnimationFrame(animate);

      window.setTimeout(() => {
        overlay.classList.add('streak-intro-leave');
        window.setTimeout(() => {
          overlay.remove();
          state.streakIntroActive = false;
          resolve();
        }, 260);
      }, 1450);
    });
  }

  function toast(message) {
    const node = document.createElement('div');
    node.className = 'toast';
    node.textContent = message;
    toastRoot.appendChild(node);
    setTimeout(() => node.remove(), 3600);
  }

  function openModal(title, content, actions = []) {
    return new Promise(resolve => {
      modalRoot.innerHTML = `
        <div class="modal-backdrop" role="presentation">
          <section class="modal" role="dialog" aria-modal="true" aria-label="${esc(title)}">
            <div class="modal-inner">
              <div class="section-head"><h2>${esc(title)}</h2><button class="icon-btn" type="button" data-modal-close aria-label="Закрыть">×</button></div>
              <div class="modal-content">${content}</div>
              <div class="modal-actions">${actions.map((a,i)=>`<button class="paper-btn ${a.className || ''}" type="button" data-modal-action="${i}">${esc(a.label)}</button>`).join('')}</div>
            </div>
          </section>
        </div>`;
      let settled = false;
      const finish = value => {
        if (settled) return;
        settled = true;
        modalRoot.innerHTML = '';
        resolve(value);
      };
      modalRoot.querySelector('[data-modal-close]')?.addEventListener('click', () => finish(null));
      modalRoot.querySelector('.modal-backdrop')?.addEventListener('click', e => {
        if (e.target.classList.contains('modal-backdrop')) finish(null);
      });
      modalRoot.querySelectorAll('[data-modal-action]').forEach(button => {
        button.addEventListener('click', () => {
          const index = Number(button.dataset.modalAction);
          const action = actions[index]?.value;
          const result = typeof action === 'function' ? action() : action;
          if (result && typeof result.then === 'function') {
            button.disabled = true;
            result.then(value => { if (value !== undefined) finish(value); })
              .catch(error => { button.disabled = false; toast(error?.message || 'Не удалось выполнить действие.'); });
          } else if (result !== undefined) {
            finish(result);
          }
        });
      });
      (modalRoot.querySelector('.modal-content input, .modal-content textarea') || modalRoot.querySelector('[data-modal-close]'))?.focus();
    });
  }

  async function confirmAction(title, message, confirmLabel = 'Подтвердить', danger = false) {
    const result = await openModal(title, `<p>${esc(message)}</p>`, [
      { label: 'Отмена', value: false },
      { label: confirmLabel, value: true, className: danger ? 'danger' : 'primary' }
    ]);
    return result === true;
  }

  function renderAuth(message = '') {
    clearToken();
    state.view = 'auth';
    nav.hidden = true;
    headerRight.innerHTML = '';
    const streakIndicator = document.getElementById('streakIndicator');
    if (streakIndicator) streakIndicator.hidden = true;
    app.innerHTML = `
      <section class="paper auth-paper">
        <div class="paper-content">
          <div class="center"><div class="brand-mark" style="margin:0 auto 12px">В</div><h1>Время играть</h1><p class="muted">Угадай слово, пока висельник не появился целиком.</p></div>
          <div class="auth-tabs">
            <button type="button" class="link-btn" id="loginTab">Войти</button>
            <button type="button" class="link-btn" id="registerTab">Регистрация</button>
          </div>
          <div id="authMessage">${message ? `<p class="form-error">${esc(message)}</p>` : ''}</div>
          <form id="authForm">
            <div class="field"><label for="authName">Имя пользователя</label><input id="authName" name="name" autocomplete="username" minlength="1" required></div>
            <div class="field"><label for="authPassword">Пароль</label><input id="authPassword" name="password" type="password" autocomplete="current-password" minlength="8" required></div>
            <div class="center" style="margin-top:20px"><button class="paper-btn primary" type="submit" id="authSubmit">Войти</button></div>
          </form>
          <p class="small muted center" style="margin:20px 0 0">При регистрации потребуется пароль от 8 символов.</p>
        </div>
      </section>`;

    let mode = 'login';
    const form = document.getElementById('authForm');
    const submit = document.getElementById('authSubmit');
    const setMode = next => {
      mode = next;
      submit.textContent = mode === 'login' ? 'Войти' : 'Создать аккаунт';
      document.getElementById('authPassword').autocomplete = mode === 'login' ? 'current-password' : 'new-password';
      document.getElementById('authMessage').innerHTML = '';
    };
    document.getElementById('loginTab').addEventListener('click', () => setMode('login'));
    document.getElementById('registerTab').addEventListener('click', () => setMode('register'));
    form.addEventListener('submit', async e => {
      e.preventDefault();
      const name = form.elements.name.value.trim();
      const password = form.elements.password.value;
      submit.disabled = true;
      try {
        if (mode === 'register') {
          await api('/auth/register', { method: 'POST', body: JSON.stringify({ name, password }) });
          toast('Аккаунт создан. Выполняем вход…');
        }
        const result = await api('/auth/login', { method: 'POST', body: JSON.stringify({ name, password }) });
        setToken(result.token);
        state.user = result.user;
        const currentStreak = Math.max(0, Number(result.user?.dayOfStreak) || 0);
        state.pendingStreakUpdate = {
          previous: Math.max(0, Number(result.previousStreak) || 0),
          current: currentStreak,
          updated: Boolean(result.streakUpdated),
          reason: 'login'
        };
        await afterAuthentication();
      } catch (error) {
        if (error.status === 403 && !error.isBanned) {
          clearToken();
          renderBanned(error.data?.reason || error.message || 'Аккаунт заблокирован.');
        } else if (state.view === 'auth') {
          document.getElementById('authMessage').innerHTML = `<p class="form-error">${esc(error.message)}</p>`;
        }
      } finally { submit.disabled = false; }
    });
  }

  function renderBanned(reason) {
    clearToken();
    state.view = 'banned';
    nav.hidden = true;
    headerRight.innerHTML = '';
    const streakIndicator = document.getElementById('streakIndicator');
    if (streakIndicator) streakIndicator.hidden = true;
    app.innerHTML = `
      <section class="paper ban-paper"><div class="paper-content">
        <div class="ban-symbol">!</div><h1>Аккаунт заблокирован</h1>
        <p>Доступ к игре для этой учётной записи ограничен администрацией.</p>
        <div class="alert-note"><strong>Причина:</strong><br>${esc(reason || 'Причина не указана.')}</div>
        <p class="muted small" style="margin-top:18px">Если вы считаете блокировку ошибочной, свяжитесь с администрацией проекта.</p>
        <button class="paper-btn" id="backToLogin">Вернуться ко входу</button>
      </div></section>`;
    document.getElementById('backToLogin').addEventListener('click', () => renderAuth());
  }

  async function afterAuthentication() {
    if (!state.user && state.token) state.user = await api('/auth/me');
    nav.hidden = false;
    await detectKeyboardLayout();
    renderHeader();
    startNoticePolling();
    if (state.pendingStreakUpdate) {
      const update = state.pendingStreakUpdate;
      state.pendingStreakUpdate = null;
      await playStreakIntro(update);
    }
    state.authReady = true;
    if (state.pendingRoomId) {
      const id = state.pendingRoomId;
      state.pendingRoomId = null;
      history.replaceState({}, '', '/');
      try { await openRoom(id, false); }
      catch (error) {
        // api() may already have switched to the blocked-account or login screen.
        // Do not replace that screen with the home page after a failed invite request.
        if (error.isBanned || state.view === 'banned' || state.view === 'auth') return;
        renderHome();
      }
    } else {
      await renderHome();
    }
    await loadNotices(false);
  }

  function renderHeader() {
    const username = state.user?.name || 'Игрок';
    updateStreakIndicator();
    headerRight.innerHTML = `
      <span class="muted">${esc(username)}</span>
      <button class="icon-btn" id="notificationsButton" title="Уведомления" aria-label="Уведомления">✉<span class="badge-count" id="noticeCount" hidden>0</span></button>
      <button class="paper-btn" id="logoutButton">Выйти</button>`;
    document.getElementById('logoutButton').addEventListener('click', () => {
      history.replaceState({}, '', '/');
      clearToken(); state.navStack = []; state.room = null; renderAuth('Вы вышли из аккаунта.');
    });
    document.getElementById('notificationsButton').addEventListener('click', () => showNotifications());
    renderNav();
  }

  function renderNav() {
    if (!state.user) { nav.hidden = true; return; }
    nav.hidden = false;
    const items = [
      ['daily','Ежедневное'], ['rooms','Комнаты'], ['notifications','Уведомления']
    ];
    if (state.user.role === 'Admin') items.push(['admin','Модерация']);
    nav.innerHTML = items.map(([id,label]) => `<button class="nav-btn ${state.view === id ? 'active' : ''}" data-view="${id}">${label}${id==='notifications' && state.notices.length ? ` · ${state.notices.length}` : ''}</button>`).join('');
    nav.querySelectorAll('[data-view]').forEach(button => button.addEventListener('click', () => {
      state.navStack = [];
      if (button.dataset.view === 'notifications') showNotificationsPage();
      else if (button.dataset.view === 'admin') showAdminList('users', 1);
      else if (button.dataset.view === 'rooms') renderRooms();
      else renderDaily();
    }));
  }

  function renderHome() { return renderDaily(); }

  async function renderDaily() {
    stopRoomPolling();
    setRootUrl();
    state.view = 'daily'; state.room = null; renderNav();
    app.innerHTML = `<section class="paper panel center"><div class="paper-content"><h1>Ежедневное задание</h1><p class="muted">Получаем сегодняшнее слово…</p></div></section>`;
    try {
      const result = await api('/game/daily/session', { method: 'POST' });
      state.dailySession = result.session;
      state.dailyStats = result.stats;
      renderDailyGame();
    } catch (error) { if (!error.isBanned) showErrorPage(error.message, () => renderDaily()); }
  }

  function statusLabel(status) {
    if (status === 'Win') return 'Победа';
    if (status === 'Fail') return 'Поражение';
    return 'Игра продолжается';
  }

  function statusClass(status) { return status === 'Win' ? 'win' : status === 'Fail' ? 'fail' : ''; }

  function hangmanSvg(mistakes) {
    const n = Math.max(0, Math.min(6, Number(mistakes) || 0));
    const lines = [
      // The gallows is kept high enough to leave a clear gap before the word.
      `<path class="ink-line" d="M70 258 V28 H300 M38 258 H112"/>`
    ];

    if (n >= 1) {
      lines.push(
        `<path class="ink-line" d="M70 68 L112 28"/>`,
        // The loop is a single continuous noose. When the head appears,
        // the head is drawn over it so the rope visibly wraps around the neck.
        `<path class="rope-line" d="M300 28 V122 C315 122 318 131 312 137 C306 143 294 143 288 137 C282 131 285 122 300 122"/>`
      );
    }

    // A small wooden stool. It disappears when the figure reaches the final stage.
    if (n >= 2 && n < 6) {
      lines.push(`<path class="ink-line chair-line" d="M269 224 H331 M277 224 L281 258 M323 224 L319 258 M281 244 H319"/>`);
    }

    if (n >= 3) {
      lines.push(
        `<ellipse class="ink-line body-line" cx="300" cy="163" rx="14" ry="26"/>`
      );

      // Legs hang more vertically in the final pose; while alive, the feet
      // angle outward and rest above the stool seat.
      if (n >= 6) {
        lines.push(`<path class="ink-line limb-line" d="M291 184 L289 231 M309 184 L311 231"/>`);
      } else {
        lines.push(`<path class="ink-line limb-line" d="M291 184 L272 219 M309 184 L328 219"/>`);
      }
    }

    if (n >= 4) {
      // Arms start at the shoulders, not at the middle of the torso.
      if (n >= 6) {
        lines.push(`<path class="ink-line limb-line" d="M288 145 L278 180 M312 145 L322 180"/>`);
      } else {
        lines.push(`<path class="ink-line limb-line" d="M288 145 L264 166 M312 145 L336 166"/>`);
      }
    }

    if (n >= 5) {
      lines.push(`<circle class="ink-line head-line head-fill" cx="300" cy="116" r="22"/>`);
      if (n < 6) {
        lines.push(`<path class="face-line" d="M291 113 Q294 110 297 113 M303 113 Q306 110 309 113 M292 124 Q300 129 308 124"/>`);
      }
    }

    if (n >= 6) {
      lines.push(`<path class="face-line" d="M291 110 L297 116 M297 110 L291 116 M303 110 L309 116 M309 110 L303 116 M292 127 Q300 120 308 127"/>`);
    }

    return `<svg class="hangman-svg" viewBox="0 0 400 285" role="img" aria-label="Виселица: ${n} из 6 ошибок">${lines.join('')}</svg>`;
  }

  function gameMarkup(session, heading, stats, context) {
    const display = session?.displayWord || '';
    const complete = session?.status && session.status !== 'Play';
    const stage = session?.mistakesCount || 0;
    const dailyStats = stats ? `
      <div class="stats-strip">
        <span>Участников: <strong>${Number(stats.numberOfParticipants || 0)}</strong></span>
        <span>Завершили: <strong>${Number(stats.completedCount || 0)}</strong></span>
        <span>Побед: <strong>${Number(stats.winRate || 0).toLocaleString('ru-RU')}%</strong></span>
      </div>` : '';
    const result = complete ? `<div class="game-result">${session.status === 'Win' ? '✓ Слово отгадано!' : '✕ Попытки закончились.'}</div>` : '';
    const rows = state.keyboardLayout === 'ru' ? RU_ROWS : EN_ROWS;
    const guessed = new Set([
      ...String(session?.guessedLetters || '').toLocaleUpperCase('ru-RU'),
      ...String(session?.wrongLetters || '').toLocaleUpperCase('ru-RU')
    ]);
    const wrongSet = new Set(String(session?.wrongLetters || '').toLocaleUpperCase('ru-RU'));
    const renderKey = letter => {
      const used = guessed.has(letter);
      const className = used ? (wrongSet.has(letter) ? 'wrong' : 'correct') : '';
      return `<button type="button" class="key ${className}" data-letter="${letter}" ${used || complete || state.busy ? 'disabled' : ''}>${letter}</button>`;
    };
    const specialKey = state.keyboardLayout === 'ru' ? `<div class="key-row special-key-row">${renderKey('Ё')}</div>` : '';
    const keyboard = specialKey + rows.map(row => `<div class="key-row">${Array.from(row).map(renderKey).join('')}</div>`).join('');

    return `
      <section class="paper game-paper">
        <div class="paper-content">
          <div class="game-top">
            <h2>${esc(heading)}</h2>
            <div class="row"><span class="status ${statusClass(session?.status)}">${esc(statusLabel(session?.status || 'Play'))}</span>
              <button class="paper-btn" type="button" id="layoutSwitch">${state.keyboardLayout === 'ru' ? 'РУС' : 'ENG'} ⇄</button></div>
          </div>
          <div class="hangman-wrap">${hangmanSvg(stage)}</div>
          <div class="game-result-slot" aria-live="polite">${result}</div>
          <div class="word-display" aria-label="Загаданное слово">${esc(display)}</div>
          ${dailyStats}
          ${complete ? '' : `<div class="keyboard ${state.keyboardLayout === 'ru' ? 'ru-keyboard' : ''}" aria-label="Виртуальная клавиатура">${keyboard}</div><p class="keyboard-hint">${isTouchDevice() ? 'На сенсорном экране используйте кнопки ниже.' : 'Можно нажимать кнопки или вводить буквы с физической клавиатуры.'} Раскладка переключается кнопкой ${state.keyboardLayout === 'ru' ? 'РУС' : 'ENG'}.</p>`}
          
        </div>
      </section>`;
  }

  function isTouchDevice() { return matchMedia('(pointer:coarse)').matches && !matchMedia('(any-pointer:fine)').matches; }

  function renderDailyGame() {
    state.view = 'daily'; renderNav();
    if (!state.dailySession) return;
    app.innerHTML = gameMarkup(state.dailySession, 'Ежедневное задание', state.dailyStats, 'daily');
    wireGameControls('daily');
  }

  function wireGameControls(context) {
    document.getElementById('layoutSwitch')?.addEventListener('click', () => {
      state.keyboardLayout = state.keyboardLayout === 'ru' ? 'en' : 'ru';
      if (context === 'daily') renderDailyGame(); else renderRoomGame();
    });
    document.querySelectorAll('[data-letter]').forEach(button => button.addEventListener('click', () => submitGuess(button.dataset.letter, context)));
    document.getElementById('backToRooms')?.addEventListener('click', renderRooms);
  }

  async function submitGuess(letter, context) {
    if (state.busy) return;
    const session = context === 'daily' ? state.dailySession : state.room?.session;
    if (!session || session.status !== 'Play') return;
    letter = String(letter || '').toLocaleUpperCase('ru-RU');
    const alreadyGuessed = new Set([
      ...String(session.guessedLetters || '').toLocaleUpperCase('ru-RU'),
      ...String(session.wrongLetters || '').toLocaleUpperCase('ru-RU')
    ]);
    if (alreadyGuessed.has(letter)) return;
    state.busy = true;
    document.querySelectorAll('[data-letter]').forEach(b => b.disabled = true);
    try {
      const result = await api(`/game/sessions/${encodeURIComponent(session.sessionId)}/guesses`, {
        method: 'POST', body: JSON.stringify({ letter })
      });
      state.busy = false;
      if (context === 'daily' && state.view !== 'daily') return;
      if (context === 'room' && (state.view !== 'room' || state.room?.session?.sessionId !== session.sessionId)) return;
      if (context === 'daily') {
        state.dailySession = result.session;
        if (result.dailyStats) state.dailyStats = result.dailyStats;
        renderDailyGame();
      } else {
        state.room.session = result.session;
        state.room.displayWord = result.session.displayWord;
        renderRoomGame();
      }
    } catch (error) {
      state.busy = false;
      if (context === 'daily' && state.view !== 'daily') return;
      if (context === 'room' && (state.view !== 'room' || state.room?.session?.sessionId !== session.sessionId)) return;
      if (!error.isBanned) toast(error.message);
      if (context === 'daily') renderDailyGame(); else renderRoomGame();
    } finally { state.busy = false; }
  }

  function renderRooms() {
    setRootUrl();
    stopRoomPolling();
    state.view = 'rooms'; state.room = null; renderNav();
    app.innerHTML = `
      <div class="stack">
        <section class="paper panel"><div class="paper-content">
          <div class="section-head"><div><h1>Мои комнаты</h1><p class="muted">Созданные вами комнаты и комнаты, где вы играете гостем.</p></div><button class="paper-btn primary" id="createRoomButton">＋ Создать комнату</button></div>
          <div class="two-col rooms-columns">
            <section class="rooms-column"><div class="room-column-head"><h2>Я создатель</h2><button class="rules-btn link-btn" id="roomRules"><span>!</span> правила</button></div><div id="createdRooms" class="stack"><p class="muted">Загружаем…</p></div></section>
            <section class="rooms-column"><div class="room-column-head"><h2>Я гость</h2><span class="room-head-spacer" aria-hidden="true"></span></div><div id="guestRooms" class="stack"><p class="muted">Загружаем…</p></div></section>
          </div>
        </div></section>
      </div>`;
    document.getElementById('createRoomButton').addEventListener('click', createRoomFlow);
    document.getElementById('roomRules').addEventListener('click', showRoomRules);
    loadRoomLists();
  }

  async function loadRoomLists() {
    try {
      const [created, guest] = await Promise.all([api('/game/rooms/created'), api('/game/rooms')]);
      if (state.view !== 'rooms') return;
      const createdHost = document.getElementById('createdRooms');
      const guestHost = document.getElementById('guestRooms');
      createdHost.innerHTML = created.length ? created.map(room => `
        <article class="paper room-card" data-open-room="${room.roomId}"><div class="paper-content">
          <div class="room-word">${state.user?.role === 'Admin' ? adminSecretWord(room.displayWord) : esc(room.displayWord)}</div><div class="room-meta"><span>Гостей: ${room.guestCount}</span><span>${formatDate(room.createdAtUtc)}</span></div>
          <div class="row" style="margin-top:10px"><button class="link-btn" data-copy-room="${room.roomId}">Скопировать приглашение</button><span class="muted small">Открыть комнату →</span></div>
        </div></article>`).join('') : '<div class="empty">Вы пока не создали ни одной комнаты.</div>';
      guestHost.innerHTML = guest.length ? guest.map(room => `
        <article class="paper room-card" data-open-room="${room.roomId}"><div class="paper-content">
          <div class="room-word">${state.user?.role === 'Admin' ? adminSecretWord(room.displayWord) : esc(room.displayWord)}</div><div class="room-meta"><span class="status ${statusClass(room.status)}">${esc(statusLabel(room.status || 'Play'))}</span><span>Ошибок: ${room.mistakesCount ?? 0}/${room.maxMistakes ?? 6}</span></div>
          <div class="room-meta"><span>Введено: ${esc(room.guessedLetters || '—')}</span><span>Ошибки: <span class="wrong-inline">${esc(room.wrongLetters || '—')}</span></span></div>
          <div class="room-meta">Нажмите, чтобы продолжить →</div>
        </div></article>`).join('') : '<div class="empty">Вы пока не присоединились ни к одной комнате.</div>';
      if (state.user?.role === 'Admin') {
        bindAdminSecretToggles(createdHost);
        bindAdminSecretToggles(guestHost);
      }
      document.querySelectorAll('[data-open-room]').forEach(card => card.addEventListener('click', e => {
        if (e.target.closest('[data-copy-room], [data-secret-toggle]')) return;
        openRoom(card.dataset.openRoom);
      }));
      document.querySelectorAll('[data-copy-room]').forEach(button => button.addEventListener('click', e => {
        e.stopPropagation(); copyInvite(button.dataset.copyRoom);
      }));
    } catch (error) { if (!error.isBanned) toast(error.message); }
  }

  async function copyInvite(roomId) {
    const url = `${location.origin}/room/${roomId}`;
    try { await navigator.clipboard.writeText(url); toast('Ссылка-приглашение скопирована.'); }
    catch {
      await openModal('Ссылка на комнату', `<p>Выделите ссылку и скопируйте её вручную:</p><div class="copy-row"><input id="inviteCopyInput" readonly value="${esc(url)}"></div>`, [{ label:'Закрыть', value:true }]);
    }
  }

  function showRoomRules() {
    openModal('Правила создания комнат', `
      <p>Комнаты предназначены для дружеской игры. Создавая комнату, вы соглашаетесь соблюдать правила:</p>
      <ol>
        <li>Не используйте оскорбления, травлю, угрозы и унизительные выражения.</li>
        <li>Не добавляйте персональные данные, пароли, адреса и другую конфиденциальную информацию.</li>
        <li>Не вводите бессмысленный набор символов, случайные буквы или текст, не предназначенный для игры.</li>
        <li>Не используйте рекламные сообщения, спам, ссылки на вредоносные ресурсы и призывы к противоправным действиям.</li>
        <li>Не обходите ограничения и не пытайтесь мешать работе сервиса.</li>
      </ol>
      <p class="alert-note">Комната, нарушающая правила, может быть удалена модератором без предварительного согласования.</p>`, [{ label:'Понятно', value:true, className:'primary' }]);
  }

  async function createRoomFlow() {
    const inputHtml = `<p>Введите загаданное слово или фразу. Ограничения на длину нет. Цифры, пробелы и знаки препинания будут открыты сразу.</p>
      <div class="field"><label for="newRoomWord">Слово или фраза</label><textarea id="newRoomWord" spellcheck="true" placeholder="Например: Путешествие в бесконечность" required></textarea></div>`;
    const entered = await openModal('Новая комната', inputHtml, [
      { label:'Отмена', value:null },
      { label:'Далее', value:() => document.getElementById('newRoomWord')?.value ?? '' , className:'primary' }
    ]);
    if (entered === null || typeof entered !== 'string') return;
    const word = entered;
    if (!word.trim()) { toast('Введите слово или фразу.'); return; }
    if (!/[A-Za-zА-Яа-яЁё]/u.test(word)) { toast('В слове должна быть хотя бы одна русская или английская буква.'); return; }
    if (/[\u0000-\u001F\u007F]/.test(word)) { toast('Уберите управляющие символы.'); return; }

    const confirmContent = `<p><strong>Проверьте написание перед созданием комнаты.</strong> После подтверждения слово увидят гости, а исправить его будет нельзя — потребуется удалить комнату и создать новую.</p>
      <div class="alert-note" style="font:600 25px var(--hand); color:var(--ink); overflow-wrap:anywhere">${esc(word)}</div>
      <p class="muted small">Проверка орфографии зависит от браузера. Перечитайте слово, включая регистр, пробелы и знаки препинания.</p>`;
    const confirmed = await openModal('Проверка слова', confirmContent, [
      { label:'Исправить', value:false },
      { label:'Подтвердить слово', value:true, className:'primary' }
    ]);
    if (!confirmed) { createRoomFlowWithWord(word); return; }
    try {
      const result = await api('/game/rooms', { method:'POST', body:JSON.stringify({ word }) });
      await showCreatedRoom(result);
      await renderRooms();
    } catch (error) { if (!error.isBanned) toast(error.message); }
  }

  async function createRoomFlowWithWord(previousWord) {
    const corrected = await openModal('Исправление слова', `<div class="field"><label for="correctedWord">Отредактируйте слово</label><textarea id="correctedWord" spellcheck="true">${esc(previousWord)}</textarea></div>`, [
      { label:'Отмена', value:null },
      { label:'Продолжить проверку', value:() => document.getElementById('correctedWord')?.value ?? '', className:'primary' }
    ]);
    if (typeof corrected === 'string' && corrected.trim()) {
      const again = await openModal('Подтвердить исправленное слово', `<p>Проверьте ещё раз. Комната будет создана именно с этим текстом:</p><div class="alert-note" style="font:600 25px var(--hand); color:var(--ink); overflow-wrap:anywhere">${esc(corrected)}</div>`, [
        { label:'Исправить ещё', value:false }, { label:'Создать комнату', value:true, className:'primary' }
      ]);
      if (!again) { createRoomFlowWithWord(corrected); return; }
      if (again) {
        try {
          const result = await api('/game/rooms', { method:'POST', body:JSON.stringify({ word:corrected }) });
          await showCreatedRoom(result); renderRooms();
        } catch (error) { if (!error.isBanned) toast(error.message); }
      }
    }
  }

  async function showCreatedRoom(result) {
    const url = `${location.origin}/room/${result.roomId}`;
    await openModal('Комната создана!', `<p>Теперь отправьте приглашение друзьям. Вы будете наблюдать за их попытками, а сами слово угадывать не сможете.</p>
      <div class="alert-note"><strong>${esc(result.word)}</strong></div>
      <div class="field"><label>Ссылка для гостей</label><input id="createdInviteUrl" readonly value="${esc(url)}"></div>`, [
        { label:'Скопировать ссылку', value:async () => { try { await navigator.clipboard.writeText(url); toast('Ссылка скопирована.'); return true; } catch { toast('Не удалось скопировать автоматически. Скопируйте ссылку из поля выше.'); return undefined; } }, className:'primary' },
        { label:'Готово', value:true }
      ]);
  }

  async function openRoom(roomId, updateUrl = true) {
    try {
      // GET is intentionally the invite-opening operation: creators observe; guests join/resume.
      const result = await api(`/game/rooms/${encodeURIComponent(roomId)}`);
      state.room = result;
      state.roomId = roomId;
      if (updateUrl) history.replaceState({}, '', `/room/${roomId}`);
      renderRoomGame();
    } catch (error) {
      if (!error.isBanned) {
        toast(error.message);
        if (updateUrl) history.replaceState({}, '', '/');
      }
      throw error;
    }
  }

  function renderRoomGame() {
    state.view = 'room'; renderNav();
    const room = state.room;
    if (!room) return renderRooms();
    if (room.isCreator) {
      startRoomPolling(room.roomId);
      const guests = room.guests || [];
      app.innerHTML = `
        <section class="paper panel"><div class="paper-content">
          <div class="section-head"><div><p class="muted small">Вы создатель комнаты</p><h1>${state.user?.role === 'Admin' ? adminSecretWord(room.displayWord) : esc(room.displayWord)}</h1><p class="muted">Вы наблюдаете за гостями. Ваша игровая сессия не создаётся.</p></div><span class="status">Гостей: ${room.guestCount}</span></div>
          <div class="row"><button class="paper-btn" id="copyCurrentInvite">Скопировать приглашение</button><button class="paper-btn" id="backRooms">К моим комнатам</button><button class="paper-btn danger" id="deleteOwnRoom">Удалить комнату</button></div>
          <hr class="dashed"><h2>Прогресс гостей</h2>
          <div class="guest-list">${guests.length ? guests.map(renderGuestCard).join('') : '<div class="empty">Пока никто не присоединился. Отправьте друзьям ссылку-приглашение.</div>'}</div>
        </div></section>`;
      document.getElementById('copyCurrentInvite').addEventListener('click', () => copyInvite(room.roomId));
      document.getElementById('backRooms').addEventListener('click', () => { history.replaceState({}, '', '/'); renderRooms(); });
      document.getElementById('deleteOwnRoom').addEventListener('click', () => deleteOwnRoom(room.roomId));
    } else {
      stopRoomPolling();
      app.innerHTML = gameMarkup(room.session, 'Комната', null, 'room');
      const top = document.querySelector('.game-top');
      if (top) top.insertAdjacentHTML('beforeend', `<button class="paper-btn" id="backRooms">Мои комнаты</button>`);
      document.getElementById('backRooms')?.addEventListener('click', () => { history.replaceState({}, '', '/'); renderRooms(); });
      wireGameControls('room');
    }
  }

  function renderGuestCard(guest) {
    const s = guest.session;
    return `<article class="guest-card">
      <div class="guest-title"><strong class="hand" style="font-size:23px">${esc(guest.name)}</strong><span class="status ${statusClass(s?.status)}">${esc(s ? statusLabel(s.status) : 'Не начал')}</span></div>
      ${s ? `<div class="room-word" style="font-size:22px;margin-top:8px">${esc(s.displayWord)}</div>
        <div class="room-meta"><span>Ошибок: ${s.mistakesCount}/${s.maxMistakes}</span><span>Угадано: ${esc(s.guessedLetters || '—')}</span><span>Ошибки: ${esc(s.wrongLetters || '—')}</span></div>` : '<p class="muted small">Сессия ещё не создана.</p>'}
    </article>`;
  }

  function startRoomPolling(roomId) {
    if (state.roomTimer) return;
    state.roomTimer = setInterval(async () => {
      if (state.view !== 'room' || !state.room?.isCreator || state.roomId !== roomId || document.hidden) return;
      try {
        const latest = await api(`/game/rooms/${encodeURIComponent(roomId)}`);
        if (state.view === 'room' && state.roomId === roomId && latest.isCreator) {
          state.room = latest;
          renderRoomGame();
        }
      } catch (error) {
        if (!error.isBanned && error.status === 404) {
          stopRoomPolling();
          toast('Комната была удалена. Проверьте уведомления.');
          history.replaceState({}, '', '/');
          renderRooms();
        }
      }
    }, 8000);
  }

  function stopRoomPolling() {
    if (state.roomTimer) clearInterval(state.roomTimer);
    state.roomTimer = null;
  }

  async function deleteOwnRoom(roomId) {
    const yes = await confirmAction('Удалить комнату?', 'Комната и все гостевые сессии будут удалены. Участники получат уведомление. Это действие нельзя отменить.', 'Удалить', true);
    if (!yes) return;
    try {
      const result = await api(`/game/rooms/${roomId}`, { method:'DELETE' });
      toast(result?.wordDeleted ? 'Комната и её пользовательское слово удалены.' : 'Комната удалена; слово сохранено из-за других ссылок.');
      history.replaceState({}, '', '/'); renderRooms();
    } catch (error) { if (!error.isBanned) toast(error.message); }
  }

  function showNotificationsPage() {
    setRootUrl();
    stopRoomPolling();
    state.view = 'notifications'; renderNav();
    app.innerHTML = `<section class="paper panel"><div class="paper-content"><div class="section-head"><div><h1>Уведомления</h1><p class="muted">Сообщения о комнатах, удалённых создателем или модератором.</p></div><button class="paper-btn" id="refreshNotices">Обновить</button></div><div id="noticeList"><p class="muted">Загружаем…</p></div></div></section>`;
    document.getElementById('refreshNotices').addEventListener('click', () => loadNotices(true));
    loadNotices(true);
  }

  async function loadNotices(showToast = false) {
    if (!state.token) return;
    try {
      state.notices = await api('/game/room-deletion-notices');
      const count = document.getElementById('noticeCount');
      if (count) { count.textContent = state.notices.length; count.hidden = !state.notices.length; }
      const navButton = nav.querySelector('[data-view="notifications"]');
      if (navButton) navButton.textContent = `Уведомления${state.notices.length ? ` · ${state.notices.length}` : ''}`;
      if (state.view === 'notifications') renderNoticeList();
      if (showToast && state.notices.length) toast(`Непрочитанных уведомлений: ${state.notices.length}`);
    } catch (error) { if (!error.isBanned && error.status !== 401) console.warn(error); }
  }

  function renderNoticeList() {
    const host = document.getElementById('noticeList');
    if (!host) return;
    host.innerHTML = state.notices.length ? `<div class="stack">${state.notices.map(n => `
      <article class="paper list-card"><div class="paper-content"><div class="room-word">${esc(n.word)}</div>
        <p>Комната <code>${esc(n.roomId)}</code> была удалена ${n.deletedByAdmin ? 'модератором' : 'создателем'}.</p>
        <div class="room-meta">${formatDate(n.deletedAtUtc)}</div>
        <div class="row" style="margin-top:10px"><button class="paper-btn" data-ack-notice="${n.id}">Отметить прочитанным</button></div>
      </div></article>`).join('')}</div>` : '<div class="empty">Новых уведомлений нет.</div>';
    host.querySelectorAll('[data-ack-notice]').forEach(button => button.addEventListener('click', async () => {
      try { await api(`/game/room-deletion-notices/${button.dataset.ackNotice}/acknowledge`, { method:'POST' }); await loadNotices(false); }
      catch (error) { if (!error.isBanned) toast(error.message); }
    }));
  }

  async function showNotifications() {
    if (state.view !== 'notifications') { showNotificationsPage(); return; }
    const content = state.notices.length ? state.notices.map(n => `<p><strong>${esc(n.word)}</strong> — комната ${esc(n.roomId)} удалена ${n.deletedByAdmin ? 'модератором' : 'создателем'}.</p>`).join('') : '<p>Новых уведомлений нет.</p>';
    await openModal('Уведомления', content, [{ label:'Открыть список', value:true, className:'primary' }]);
    showNotificationsPage();
  }

  function startNoticePolling() {
    stopNoticePolling();
    state.noticeTimer = setInterval(() => { if (!document.hidden && state.token) loadNotices(false); }, 20000);
  }
  function stopNoticePolling() { if (state.noticeTimer) clearInterval(state.noticeTimer); state.noticeTimer = null; }

  function formatDate(value) {
    if (!value) return '';
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? '' : date.toLocaleString('ru-RU', { day:'2-digit', month:'2-digit', year:'numeric' });
  }

  function showErrorPage(message, retry) {
    app.innerHTML = `<section class="paper panel center"><div class="paper-content"><h1>Не удалось загрузить данные</h1><p>${esc(message)}</p><button class="paper-btn primary" id="retryButton">Повторить</button></div></section>`;
    document.getElementById('retryButton').addEventListener('click', retry);
  }

  async function showAdminList(kind = 'users', page = 1) {
    if (state.user?.role !== 'Admin') return renderHome();
    setRootUrl();
    stopRoomPolling();
    state.view = 'admin'; state.adminKind = kind; state.adminPage = page; renderNav();
    app.innerHTML = `<section class="paper panel"><div class="paper-content">
      <div class="section-head"><div><h1>Модерация</h1><p class="muted">Пользователи, комнаты и словарь игры.</p></div>
        <div class="row admin-tabs">
          <button class="paper-btn ${kind==='users'?'primary':''}" id="adminUsersTab">Пользователи</button>
          <button class="paper-btn ${kind==='rooms'?'primary':''}" id="adminRoomsTab">Комнаты</button>
          <button class="paper-btn ${kind==='dictionary'?'primary':''}" id="adminDictionaryTab">Словарь</button>
        </div>
      </div>
      <div id="adminRows"><p class="muted">Загружаем…</p></div>
    </div></section>`;
    document.getElementById('adminUsersTab').addEventListener('click', () => showAdminList('users', 1));
    document.getElementById('adminRoomsTab').addEventListener('click', () => showAdminList('rooms', 1));
    document.getElementById('adminDictionaryTab').addEventListener('click', () => showAdminList('dictionary', 1));

    if (kind === 'dictionary') {
      renderAdminDictionary();
      return;
    }

    try {
      const result = await api(`/admin/${kind}?page=${page}`);
      state.adminList = result;
      renderAdminRows();
    } catch (error) { if (!error.isBanned) showErrorPage(error.message, () => showAdminList(kind, page)); }
  }

  function renderAdminDictionary() {
    const host = document.getElementById('adminRows');
    if (!host) return;
    host.innerHTML = `
      <section class="dictionary-panel">
        <div class="alert-note">
          <strong>Формат файла</strong>
          <ul class="csv-help-list">
            <li>Файл должен иметь расширение <code>.csv</code> и кодировку UTF-8.</li>
            <li>Первая строка — единственный заголовок <code>Word</code>.</li>
            <li>Каждая следующая непустая строка содержит одно слово или название целиком; в нём должна быть хотя бы одна русская или английская буква.</li>
            <li>Для запятых и кавычек внутри названия используйте стандартное CSV-кавычкование. Управляющие символы и переносы строк в самом слове не допускаются.</li>
            <li>Максимальный размер файла — 10 МБ. Регистр будет приведён к верхнему.</li>
          </ul>
        </div>
        <div class="csv-example">
          <div class="guest-title"><strong>Пример содержимого</strong><button class="link-btn" type="button" id="downloadCsvTemplate">Скачать пример CSV</button></div>
          <pre>Word
NARUTO
ONE PIECE
"RE:ZERO"
ДОКТОР СТОУН</pre>
        </div>
        <form id="dictionaryImportForm" class="dictionary-form">
          <div class="field">
            <label for="dictionaryCsvFile">CSV-файл со словами</label>
            <input id="dictionaryCsvFile" name="file" type="file" accept=".csv,text/csv" required>
            <span class="muted small" id="dictionaryFileInfo">Файл ещё не выбран.</span>
          </div>
          <div class="row">
            <button class="paper-btn primary" id="dictionaryImportButton" type="submit" disabled>Загрузить в словарь</button>
          </div>
          <div id="dictionaryImportResult" class="upload-result" role="status" aria-live="polite" hidden></div>
        </form>
        <p class="muted small">Уже существующие слова и дубликаты внутри файла повторно не добавляются. Импорт дополняет словарь и не удаляет имеющиеся записи.</p>
      </section>`;

    const fileInput = document.getElementById('dictionaryCsvFile');
    const fileInfo = document.getElementById('dictionaryFileInfo');
    const importButton = document.getElementById('dictionaryImportButton');
    const resultBox = document.getElementById('dictionaryImportResult');

    fileInput.addEventListener('change', () => {
      const file = fileInput.files?.[0] || null;
      if (!file) {
        fileInfo.textContent = 'Файл ещё не выбран.';
        importButton.disabled = true;
        return;
      }
      const isCsv = file.name.toLowerCase().endsWith('.csv');
      const isWithinLimit = file.size <= 10 * 1024 * 1024;
      fileInfo.textContent = `${file.name} · ${(file.size / 1024).toFixed(1)} КБ`;
      importButton.disabled = !isCsv || !isWithinLimit || file.size === 0;
      if (!isCsv) fileInfo.textContent += ' — выберите файл с расширением .csv.';
      else if (!isWithinLimit) fileInfo.textContent += ' — превышен лимит 10 МБ.';
      else if (file.size === 0) fileInfo.textContent += ' — файл пуст.';
      resultBox.hidden = true;
    });

    document.getElementById('downloadCsvTemplate').addEventListener('click', () => {
      const content = '\uFEFFWord\r\nNARUTO\r\nONE PIECE\r\n"RE:ZERO"\r\nДОКТОР СТОУН\r\n';
      const blob = new Blob([content], { type: 'text/csv;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = 'gallows-words-template.csv';
      document.body.appendChild(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    });

    document.getElementById('dictionaryImportForm').addEventListener('submit', async event => {
      event.preventDefault();
      const file = fileInput.files?.[0];
      if (!file || importButton.disabled) return;

      const formData = new FormData();
      formData.append('file', file, file.name);
      importButton.disabled = true;
      importButton.textContent = 'Импортируем…';
      resultBox.hidden = true;
      try {
        const result = await api('/admin/words', { method: 'POST', body: formData });
        const read = Number(result.readCount || 0);
        const added = Number(result.addedCount || 0);
        const skipped = Number(result.skippedCount ?? Math.max(0, read - added));
        resultBox.className = 'upload-result success';
        resultBox.textContent = `Импорт завершён. Прочитано строк: ${read}. Добавлено новых слов: ${added}. Пропущено повторов: ${skipped}.`;
        resultBox.hidden = false;
        fileInput.value = '';
        fileInfo.textContent = 'Файл ещё не выбран.';
        toast(`В словарь добавлено слов: ${added}.`);
      } catch (error) {
        if (!error.isBanned) {
          resultBox.className = 'upload-result error';
          resultBox.textContent = error.message || 'Не удалось импортировать CSV.';
          resultBox.hidden = false;
        }
      } finally {
        importButton.textContent = 'Загрузить в словарь';
        importButton.disabled = !fileInput.files?.length;
      }
    });
  }

  function renderAdminRows() {
    const data = state.adminList;
    const host = document.getElementById('adminRows');
    if (!data || !host) return;
    if (state.adminKind === 'users') {
      host.innerHTML = data.items.length ? `<div class="stack">${data.items.map(u => `
        <article class="paper list-card" data-admin-user="${u.id}"><div class="paper-content"><div class="guest-title"><strong class="room-word">${esc(u.name)}</strong><span class="status ${u.isBanned?'fail':''}">${u.isBanned?'Заблокирован':esc(u.role)}</span></div><div class="room-meta"><span>ID: ${u.id}</span><span>Стрик: ${u.dayOfStreak}</span><span>Вход: ${formatDate(u.lastEntry)}</span></div></div></article>`).join('')}</div>` : '<div class="empty">Пользователей нет.</div>';
      host.querySelectorAll('[data-admin-user]').forEach(card => card.addEventListener('click', () => openAdminUser(Number(card.dataset.adminUser))));
    } else {
      host.innerHTML = data.items.length ? `<div class="stack">${data.items.map(r => `
        <article class="paper list-card" data-admin-room="${r.id}"><div class="paper-content"><div class="room-word">${adminSecretWord(r.word)}</div><div class="room-meta"><span>Создатель: ${esc(r.creator.name)}</span><span>Гостей: ${r.guestCount}</span><span>${formatDate(r.createdAtUtc)}</span></div></div></article>`).join('')}</div>` : '<div class="empty">Комнат нет.</div>';
      bindAdminSecretToggles(host);
      host.querySelectorAll('[data-admin-room]').forEach(card => card.addEventListener('click', () => openAdminRoom(card.dataset.adminRoom)));
    }
    host.insertAdjacentHTML('beforeend', `<div class="pagination"><button class="paper-btn" id="prevPage" ${data.page<=1?'disabled':''}>← Назад</button><span>Страница ${data.page} из ${Math.max(1,data.totalPages)} · записей: ${data.totalCount}</span><button class="paper-btn" id="nextPage" ${data.page>=data.totalPages?'disabled':''}>Вперёд →</button></div>`);
    document.getElementById('prevPage')?.addEventListener('click', () => showAdminList(state.adminKind, Math.max(1,data.page-1)));
    document.getElementById('nextPage')?.addEventListener('click', () => showAdminList(state.adminKind, Math.min(data.totalPages,data.page+1)));
  }

  function pushAdminView(back) { state.navStack.push(back); }
  function goAdminBack() {
    const previous = state.navStack.pop();
    if (previous) previous(); else showAdminList(state.adminKind, state.adminPage);
  }

  async function openAdminUser(userId, push = true, backAction = null) {
    stopRoomPolling();
    if (push) pushAdminView(backAction || (() => showAdminList(state.adminKind, state.adminPage)));
    app.innerHTML = `<section class="paper panel"><div class="paper-content"><p>Загружаем профиль…</p></div></section>`;
    try {
      const data = await api(`/admin/users/${userId}`);
      renderAdminUser(data);
    } catch (error) { if (!error.isBanned) showErrorPage(error.message, () => openAdminUser(userId, false)); }
  }

  function renderAdminUser(data) {
    const u = data.user;
    state.currentAdminUserId = u.id;
    app.innerHTML = `
      <section class="paper panel"><div class="paper-content">
        <div class="section-head"><div><button class="link-btn" id="adminBack">← Назад</button><h1>${esc(u.name)}</h1><p class="muted">Профиль пользователя · ID ${u.id}</p></div><span class="status ${u.isBanned?'fail':''}">${u.isBanned?'Заблокирован':esc(u.role)}</span></div>
        <div class="two-col"><div class="alert-note"><strong>Статистика аккаунта</strong><p>Роль: ${esc(u.role)}<br>Стрик: ${u.dayOfStreak}<br>Последний вход: ${formatDate(u.lastEntry)}<br>Блокировка: ${u.isBanned ? esc(u.reasonForBan || 'Причина не указана') : 'нет'}</p></div>
          <div class="stack"><button class="paper-btn" id="toggleRole">${u.role === 'Admin' ? 'Снять права администратора' : 'Назначить администратором'}</button><button class="paper-btn ${u.isBanned?'primary':'danger'}" id="toggleBan">${u.isBanned ? 'Разблокировать' : 'Заблокировать'}</button></div></div>
        <hr class="dashed"><h2>Созданные комнаты (${data.createdRooms.length})</h2><div class="stack" id="userCreatedRooms">${renderUserRoomList(data.createdRooms, false)}</div>
        <hr class="dashed"><h2>Комнаты, где пользователь гость (${data.guestRooms.length})</h2><div class="stack" id="userGuestRooms">${renderUserRoomList(data.guestRooms, true)}</div>
      </div></section>`;
    document.getElementById('adminBack').addEventListener('click', goAdminBack);
    bindAdminSecretToggles(app);
    document.querySelectorAll('[data-open-admin-room]').forEach(el => el.addEventListener('click', () => openAdminRoom(el.dataset.openAdminRoom, true, () => openAdminUser(u.id, false))));
    document.getElementById('toggleRole').addEventListener('click', () => changeUserRole(u));
    document.getElementById('toggleBan').addEventListener('click', () => changeBan(u));
  }

  function renderUserRoomList(rooms, isGuest = false) {
    if (!rooms.length) return '<div class="empty">Нет комнат.</div>';
    return rooms.map(r => `<article class="guest-card" data-open-admin-room="${r.roomId}"><div class="guest-title"><strong class="room-word" style="font-size:22px">${adminSecretWord(r.displayWord)}</strong><span class="status ${statusClass(r.status)}">${r.status ? esc(statusLabel(r.status)) : (isGuest ? 'Гость' : 'Создатель')}</span></div><div class="room-meta"><span>Гостей: ${r.guestCount}</span>${r.status ? `<span>Ошибок: ${r.mistakesCount ?? 0}/${r.maxMistakes ?? 6}</span>` : ''}<span>${formatDate(r.createdAtUtc)}</span></div>${r.status ? `<div class="room-meta"><span>Введено: ${esc(r.guessedLetters || '—')}</span><span>Ошибки: <span class="wrong-inline">${esc(r.wrongLetters || '—')}</span></span></div>` : ''}<p class="muted small">Открыть комнату →</p></article>`).join('');
  }

  async function changeUserRole(user) {
    const nextRole = user.role === 'Admin' ? 'User' : 'Admin';
    const yes = await confirmAction('Изменить роль?', `Назначить пользователю «${user.name}» роль ${nextRole}?`, 'Изменить');
    if (!yes) return;
    try { await api(`/admin/users/${user.id}/role`, { method:'PUT', body:JSON.stringify({ role:nextRole }) }); toast('Роль обновлена.'); openAdminUser(user.id, false); }
    catch (error) { if (!error.isBanned) toast(error.message); }
  }

  async function changeBan(user) {
    let reason = '';
    if (!user.isBanned) {
      const result = await openModal('Причина блокировки', `<p>Укажите причину. Она будет показана пользователю при следующей попытке входа или API-запросе.</p><div class="field"><label for="banReason">Причина</label><textarea id="banReason" placeholder="Нарушение правил…"></textarea></div>`, [
        { label:'Отмена', value:null }, { label:'Продолжить', value:() => document.getElementById('banReason')?.value.trim() || '', className:'danger' }
      ]);
      if (result === null) return;
      reason = result;
    }
    const yes = await confirmAction(user.isBanned ? 'Разблокировать пользователя?' : 'Заблокировать пользователя?', user.isBanned ? `Снять блокировку с «${user.name}»?` : `Заблокировать «${user.name}»? Пользователь будет немедленно отключён от API. Причина: ${reason || 'не указана'}`, user.isBanned ? 'Разблокировать' : 'Заблокировать', !user.isBanned);
    if (!yes) return;
    try {
      await api(`/admin/users/${user.id}/ban`, { method:'PUT', body:JSON.stringify({ isBanned:!user.isBanned, reasonForBan:reason }) });
      toast(user.isBanned ? 'Блокировка снята.' : 'Пользователь заблокирован.'); openAdminUser(user.id, false);
    } catch (error) { if (!error.isBanned) toast(error.message); }
  }

  async function openAdminRoom(roomId, push = true, backAction = null) {
    stopRoomPolling();
    if (push) pushAdminView(backAction || (() => showAdminList('rooms', state.adminPage)));
    app.innerHTML = `<section class="paper panel"><div class="paper-content"><p>Загружаем комнату…</p></div></section>`;
    try {
      const data = await api(`/admin/rooms/${roomId}`);
      renderAdminRoom(data);
    } catch (error) { if (!error.isBanned) showErrorPage(error.message, () => openAdminRoom(roomId, false)); }
  }

  function openAdminUserFromStackFallback() {
    if (state.navStack.length) return goAdminBack();
    showAdminList('rooms', state.adminPage);
  }

  function renderAdminRoom(room) {
    state.currentAdminRoomId = room.roomId;
    app.innerHTML = `
      <section class="paper panel"><div class="paper-content">
        <div class="section-head"><div><button class="link-btn" id="adminBack">← Назад</button><h1>${adminSecretWord(room.displayWord)}</h1><p class="muted">Комната · ${esc(room.roomId)} · ${formatDate(room.createdAtUtc)}</p></div><button class="paper-btn danger" id="adminDeleteRoom">Удалить комнату</button></div>
        <div class="alert-note"><strong>Создатель:</strong> <button class="link-btn" id="creatorLink">${esc(room.creator.name)}</button> · ID ${room.creator.id} · ${esc(room.creator.role)}${room.creator.isBanned?' · заблокирован':''}</div>
        <hr class="dashed"><h2>Гости (${room.guestCount})</h2><div class="guest-list">${room.guests.length ? room.guests.map(g => `<article class="guest-card"><div class="guest-title"><button class="link-btn" data-admin-guest="${g.userId}">${esc(g.name)}</button><span class="status ${statusClass(g.session?.status)}">${esc(g.session ? statusLabel(g.session.status) : 'Не начал')}</span></div>${g.session ? `<div class="room-word" style="font-size:22px;margin-top:6px">${adminSecretWord(g.session.displayWord)}</div><div class="room-meta"><span>Ошибок: ${g.session.mistakesCount}/${g.session.maxMistakes}</span><span>Угадано: ${esc(g.session.guessedLetters || '—')}</span><span>Ошибки: ${esc(g.session.wrongLetters || '—')}</span></div>` : '<p class="muted small">Сессия не создана.</p>'}</article>`).join('') : '<div class="empty">Гостей пока нет.</div>'}</div>
      </div></section>`;
    bindAdminSecretToggles(app);
    document.getElementById('adminBack').addEventListener('click', goAdminBack);
    document.getElementById('creatorLink').addEventListener('click', () => openAdminUser(room.creator.id, true, () => openAdminRoom(room.roomId, false)));
    document.querySelectorAll('[data-admin-guest]').forEach(b => b.addEventListener('click', () => openAdminUser(Number(b.dataset.adminGuest), true, () => openAdminRoom(room.roomId, false))));
    document.getElementById('adminDeleteRoom').addEventListener('click', async () => {
      const yes = await confirmAction('Удалить комнату?', `Удалить «${room.displayWord}»? Комнатные сессии и принадлежащее ей пользовательское слово будут удалены, если на слово не ссылаются другие записи. Участники получат уведомления.`, 'Удалить', true);
      if (!yes) return;
      try {
        const result = await api(`/admin/rooms/${room.roomId}`, { method:'DELETE' });
        toast(result?.wordDeleted ? 'Комната и её слово удалены.' : 'Комната удалена; слово оставлено из-за других ссылок.');
        goAdminBack();
      }
      catch (error) { if (!error.isBanned) toast(error.message); }
    });
  }

  // Desktop keyboard input follows the active OS layout via KeyboardEvent.key.
  // The on-screen layout defaults to the browser locale because browsers do not expose
  // the operating system's currently selected keyboard layout to web pages.
  if (navigator.keyboard?.addEventListener) {
    navigator.keyboard.addEventListener('layoutchange', async () => {
      await detectKeyboardLayout();
      if (state.view === 'daily') renderDailyGame();
      else if (state.view === 'room' && state.room && !state.room.isCreator) renderRoomGame();
    });
  }

  document.addEventListener('keydown', event => {
    if (isTouchDevice() || event.ctrlKey || event.altKey || event.metaKey) return;
    if (event.target && /INPUT|TEXTAREA|SELECT/.test(event.target.tagName)) return;
    if (!event.key || event.key.length !== 1 || !/[A-Za-zА-Яа-яЁё]/u.test(event.key)) return;

    const context = state.view === 'daily' ? 'daily' : state.view === 'room' && state.room && !state.room.isCreator ? 'room' : null;
    if (!context) return;
    const session = context === 'daily' ? state.dailySession : state.room.session;
    if (session?.status !== 'Play') return;

    event.preventDefault();
    // KeyboardEvent.key содержит символ активной системной раскладки.
    // Синхронизируем экранную клавиатуру с ней, даже если браузер не поддерживает layoutchange.
    syncKeyboardLayoutFromKey(event.key);

    const letter = event.key.toLocaleUpperCase('ru-RU');
    const alreadyGuessed = new Set([
      ...String(session.guessedLetters || '').toLocaleUpperCase('ru-RU'),
      ...String(session.wrongLetters || '').toLocaleUpperCase('ru-RU')
    ]);
    if (alreadyGuessed.has(letter)) return;
    submitGuess(letter, context);
  });

  async function boot() {
    if (!state.token) return renderAuth();
    if (tokenExpired(state.token)) {
      clearToken();
      return renderAuth('Срок действия авторизации истёк. Войдите снова.');
    }
    try {
      scheduleTokenExpiry(state.token);
      state.user = await api('/auth/me');
      await afterAuthentication();
    } catch (error) {
      if (error.isBanned) return;
      if (error.status === 401) return;
      showErrorPage(error.message, boot);
    }
  }

  boot();
})();

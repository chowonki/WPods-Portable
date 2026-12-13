import { createBatteries } from '../components/batteryRing';
import { NavRow, Note } from '../components/common';
import { createDeviceMenu } from '../components/deviceMenu';
import { createSwitchRow } from '../components/switchRow';
import { setAttr, setChecked, setDisabled, setHidden, setText } from '../dom';
import { post } from '../host';
import { t } from '../i18n';
import { Art, Icon, Spinner } from '../icons';
import type { Art as ModelArt } from '../protocol';
import { current, store } from '../state';
import { getTheme, getUseAccent } from '../theme';
import { LegalFoot } from './legal';
import { micTestNav } from './micTest';
import type { Ctx, Page } from './page';
import { SetupCard } from './setup';
import { createAccentControl, createThemeControl } from './windowsSettings';

// The model in a nearby broadcast cannot identify a paired device. Only the
// selected Windows device gets a connect button, never an anonymous reading.
const createEstimateRow = () => {
  const rings = createBatteries(false);
  let title!: HTMLSpanElement;
  const row = (
    <div class="wp-row wp-row--stack wp-estimate">
      <span class="t-body-strong" ref={title} />
      {rings.el}
    </div>
  );

  return { row, title, rings };
};

export const createStandalone = (ctx: Ctx): Page => {
  const legal = LegalFoot(ctx);
  const theme = createThemeControl();
  const test = micTestNav(ctx);
  const accent = createAccentControl();
  const notify = createSwitchRow({
    id: 'nearbyNotification',
    title: 'portable.notify',
    desc: 'portable.notifyDesc',
    onChange: (value) => {
      store.showCasePopup = value;
      post({ type: 'setCasePopup', value });
    },
  });
  const latency = createSwitchRow({
    id: 'lowLatency',
    title: 'windows.latency',
    desc: null,
    stack: true,
    onChange: (value) => {
      const d = current();
      if (d) {
        d.host.lowLatency = value;
        post({ type: 'setHostSetting', name: 'lowLatency', id: d.id, value });
        ctx.update('windows');
      }
    },
  });
  const batteryNote = Note({ label: 'windows.latencyNote', warning: true });
  latency.row.append(batteryNote);
  const mixer = NavRow({
    icon: 'mixer',
    title: 'mixer.title',
    desc: 'mixer.desc',
    onclick: () => {
      ctx.go('mixer');
    },
  });
  const hotkeys = NavRow({
    icon: 'keyboard',
    title: 'hotkeys.title',
    desc: 'portable.hotkeys',
    onclick: () => {
      ctx.go('hotkeys');
    },
  });
  const pair = (): void => {
    ctx.go('pair');
  };
  const menu = createDeviceMenu({
    onPair: pair,
    onPick: (id) => {
      store.selected = id;
      ctx.update('hero', 'windows');
    },
  });
  let artKey: ModelArt | 'empty' = 'empty';
  let art = Art({ model: artKey, class: 'wp-hero__art' });
  let empty!: HTMLDivElement;
  let paired!: HTMLDivElement;
  let status!: HTMLSpanElement;
  let statusText!: HTMLSpanElement;
  let action!: HTMLButtonElement;
  let reconnect!: HTMLButtonElement;
  let pairBtn!: HTMLButtonElement;
  let estimates!: HTMLDivElement;
  let waiting!: HTMLDivElement;
  let disclaimer!: HTMLParagraphElement;
  let language!: HTMLButtonElement;
  let languageName!: HTMLSpanElement;
  const rows: ReturnType<typeof createEstimateRow>[] = [];
  const el = (
    <div class="wp-page wp-standalone">
      <section class="wp-card wp-hero" l:aria-label="home.yourAirPods">
        {art}
        <div class="wp-hero__id" ref={empty}>
          <h1 class="wp-empty__title" l:text="empty.title" />
          <p class="wp-hero__hint" l:text="empty.body" />
        </div>
        <div class="wp-hero__id" ref={paired}>
          {menu.el}
          <span class="wp-status" role="status" ref={status}>
            <Spinner class="wp-spinner--sm" />
            <span class="wp-status__dot" />
            <span ref={statusText} />
          </span>
        </div>
        <div class="wp-hero__actions">
          <button
            type="button"
            ref={action}
            onclick={() => {
              const d = current();
              if (d) {
                const type = d.conn === 'connected'
                  ? 'disconnect'
                  : d.conn === 'connecting' ? 'cancel' : 'connect';
                post({ type, id: d.id });
              }
            }}
          />
          <button
            type="button"
            class="wp-btn wp-btn--primary"
            ref={reconnect}
            l:text="home.reconnect"
            onclick={() => {
              const d = current();
              if (d?.conn === 'connected') {
                post({ type: 'reconnect', id: d.id });
              }
            }}
          />
          <button type="button" ref={pairBtn} onclick={pair}>
            <Icon name="plus" />
            <span l:text="pair.title" />
          </button>
        </div>
      </section>
      <section class="wp-group">
        <h2 class="wp-group__title" l:text="portable.nearby" />
        <div class="wp-list" ref={estimates} aria-live="polite">
          <div class="wp-row" ref={waiting}>
            <span class="wp-steps__icon"><Icon name="bluetooth" /></span>
            <div class="wp-row__text">
              <span class="wp-row__title" l:text="portable.waiting" />
              <span class="wp-row__desc" l:text="portable.hint" />
            </div>
          </div>
        </div>
        <p class="wp-group__foot" l:text="portable.disclaimer" ref={disclaimer} />
      </section>
      <section class="wp-group">
        <h2 class="wp-group__title" l:text="portable.audio" />
        <div class="wp-list">
          {test}
          {mixer}
          {hotkeys}
          {latency.row}
        </div>
      </section>
      <section class="wp-group">
        <h2 class="wp-group__title" l:text="portable.settings" />
        <div class="wp-list">
          <button
            type="button"
            class="wp-row wp-row--nav"
            onclick={() => {
              post({ type: 'openBluetoothSettings' });
            }}
          >
            <Icon name="bluetooth" />
            <span class="wp-row__text" l:text="empty.openBluetooth" />
            <span class="wp-row__end"><Icon name="external" /></span>
          </button>
          {notify.row}
          <div class="wp-row wp-theme-row">
            <Icon name="window" />
            <span class="wp-row__text" l:text="windows.theme" />
            {theme.el}
          </div>
          {accent.row}
          <button
            type="button"
            class="wp-row wp-row--nav"
            ref={language}
            onclick={() => {
              ctx.go('language');
            }}
          >
            <Icon name="globe" />
            <span class="wp-row__text" l:text="lang.title" />
            <span class="wp-row__end">
              <span class="wp-row__value" ref={languageName} />
              <Icon name="chevron-right" />
            </span>
          </button>
        </div>
      </section>
      <SetupCard />
      <div class="wp-standalone__foot">
        {legal.el}
        <button
          type="button"
          class="wp-btn wp-btn--subtle"
          onclick={() => {
            post({ type: 'quit' });
          }}
        >
          <Icon name="power" />
          <span l:text="tray.quit" />
        </button>
      </div>
    </div>
  ) as HTMLDivElement;

  const renderHero = (): void => {
    const d = current();
    const model = d?.art ?? 'empty';
    if (model !== artKey) {
      artKey = model;
      const next = Art({ model, class: 'wp-hero__art' });
      art.replaceWith(next);
      art = next;
    }
    setAttr(art, 'aria-label', t(`art.${model}`));
    setHidden(empty, !!d);
    setHidden(paired, !d);
    setHidden(action, !d);
    setHidden(reconnect, d?.conn !== 'connected');
    setAttr(pairBtn, 'class', d ? 'wp-btn wp-btn--secondary' : 'wp-btn wp-btn--primary');
    if (!d) {
      return;
    }
    menu.render(store.devices, d);
    const connected = d.conn === 'connected';
    const busy = d.conn === 'connecting';
    const kind = connected ? 'connected' : busy ? 'busy' : 'disconnected';
    setAttr(status, 'class', `wp-status wp-status--${kind}`);
    setText(
      statusText,
      connected && d.name !== d.model
        ? t('status.connectedModel', { model: d.model })
        : t(`status.${d.conn}`),
    );
    setAttr(action, 'class', connected || busy ? 'wp-btn wp-btn--secondary' : 'wp-btn wp-btn--primary');
    setText(action, t(connected ? 'home.disconnect' : busy ? 'home.cancel' : 'home.connect'));
  };

  const renderEstimates = (): void => {
    const count = store.estimates.length;
    setHidden(waiting, count > 0);
    setHidden(disclaimer, count === 0);
    while (rows.length > count) {
      rows.pop()!.row.remove();
    }
    for (const [i, e] of store.estimates.entries()) {
      if (!rows[i]) {
        const next = createEstimateRow();
        rows.push(next);
        estimates.append(next.row);
      }
      const { title, rings } = rows[i];
      setText(title, e.model);
      rings.update(e.batteries, { left: '', right: '' }, e.art === 'pro' ? 'case-pro' : 'case');
    }
  };

  return {
    el,
    sections: {
      hero: renderHero,
      estimates: renderEstimates,
      windows: () => {
        const d = current();
        setDisabled(latency.input, !d);
        setChecked(latency.input, d?.host.lowLatency === true);
        setHidden(batteryNote, !d?.host.lowLatency);
        setText(
          latency.desc,
          d ? t('portable.latency', { name: d.name }) : t('portable.pairFirst'),
        );
        setChecked(notify.input, store.showCasePopup);
        setChecked(accent.input, getUseAccent());
        theme.set(getTheme());
        const lang = store.languageByCode.get(store.language);
        setText(languageName, lang ? lang.originalName : t('lang.sameAsWindows'));
      },
    },
    returnFocus: (from) => {
      switch (from) {
        case 'micTest':
          return test;
        case 'language':
          return language;
        case 'pair':
          return pairBtn;
        case 'mixer':
          return mixer;
        case 'hotkeys':
          return hotkeys;
        default:
          return legal.link;
      }
    },
  };
};

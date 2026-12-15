/* Shown instead of every AirPods page when the PC's only Bluetooth adapters aren't connected over USB (UART, SDIO;
   error B3), which WPods can't work with. */
import { setHidden, setText } from '../dom';
import { post } from '../host';
import { bindAttr, t } from '../i18n';
import { Art, Icon } from '../icons';
import { LegalFoot } from './legal';
import { micTestNav } from './micTest';
import type { Ctx, Page } from './page';
import { store } from '../state';

export const createUnsupported = (ctx: Ctx): Page => {
  const legal = LegalFoot(ctx);
  const test = micTestNav(ctx);
  const art = Art({ model: 'empty', class: 'wp-empty__art' });
  bindAttr(art, 'aria-label', 'art.empty');
  let body!: HTMLParagraphElement;
  let toLanguage!: HTMLButtonElement;
  let basic!: HTMLButtonElement;
  let basicNote!: HTMLParagraphElement;
  const el = (
    <div class="wp-page">
      <div class="wp-empty">
        {art}
        <h1 class="wp-empty__title" l:text="adapter.title" />
        <p class="wp-empty__body" role="alert" ref={body} />
        <p class="wp-empty__body" ref={basicNote} l:text="portable.useBasicDesc" />
        <div class="wp-empty__actions">
          <button
            type="button"
            class="wp-btn wp-btn--primary"
            ref={basic}
            onclick={() => {
              post({ type: 'useBasicMode' });
            }}
          >
            <span l:text="portable.useBasic" />
          </button>
          <button
            type="button"
            class="wp-btn wp-btn--subtle"
            ref={toLanguage}
            onclick={() => {
              ctx.go('language');
            }}
          >
            <Icon name="globe" />
            <span l:text="lang.title" />
          </button>
        </div>
      </div>
      <div class="wp-list">{test}</div>
      {legal.el}
    </div>
  ) as HTMLDivElement;

  return {
    el,
    // Hooked to the title section because every section reruns on a language change.
    sections: {
      title: () => {
        setText(body, t('adapter.body', { code: 'B3' }));
        // Only the portable build can fall back: the installed app has no basic mode.
        setHidden(basic, !store.portable);
        setHidden(basicNote, !store.portable);
      },
    },
    returnFocus: (from) =>
      from === 'language' ? toLanguage : from === 'micTest' ? test : legal.link,
  };
};

import { Note } from '../components/common';
import { setHidden } from '../dom';
import { post } from '../host';
import { Icon } from '../icons';
import { store } from '../state';

// This page is only reachable in standalone mode. The native host owns the
// download and installer. An explicit retry is independent of first launch.
export const SetupCard = (): HTMLElement => {
  let retry!: HTMLButtonElement;
  let dialog!: HTMLDialogElement;
  let cancel!: HTMLButtonElement;
  const card = (
    <section class="wp-group">
      <h2 class="wp-group__title" l:text="portable.advanced" />
      <div class="wp-card wp-setup">
        <p class="wp-row__title" l:text="portable.advancedDesc" />
        <p class="wp-row__desc" l:text="portable.detect" />
        <button
          type="button"
          class="wp-btn wp-btn--secondary"
          ref={retry}
          aria-haspopup="dialog"
          onclick={() => {
            dialog.showModal();
            cancel.focus();
          }}
        >
          <Icon name="download" />
          <span l:text="portable.openSetup" />
        </button>
      </div>
      <dialog
        class="wp-setup-dialog"
        aria-labelledby="setupTitle"
        aria-describedby="setupDetails"
        ref={dialog}
      >
        <h2 class="wp-steps__title" id="setupTitle" l:text="portable.confirm" />
        {Note({ label: 'portable.warning', id: 'setupDetails', warning: true })}
        <div class="wp-hero__actions">
          <button
            type="button"
            class="wp-btn wp-btn--secondary"
            l:text="home.cancel"
            ref={cancel}
            onclick={() => {
              dialog.close();
            }}
          />
          <button
            type="button"
            class="wp-btn wp-btn--primary"
            l:text="portable.continue"
            onclick={() => {
              dialog.close();
              if (store.setupAvailable) {
                post({ type: 'openSetup' });
              }
            }}
          />
        </div>
      </dialog>
    </section>
  );
  setHidden(retry, !store.setupAvailable);

  return card as HTMLElement;
};

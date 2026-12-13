import { NavRow, Note } from '../components/common';
import { setAttr, setDisabled, setHidden, setText } from '../dom';
import { post } from '../host';
import { t } from '../i18n';
import { Icon } from '../icons';
import type { MixerDevice } from '../protocol';
import { idleMicTest, store } from '../state';
import type { Ctx, Page } from './page';

const LIMIT_MS = 10_000;
const FLOOR_DB = -60;
const clock = (ms: number): string => {
  const tenths = Math.floor(Math.min(LIMIT_MS, Math.max(0, ms)) / 100);

  return `0:${String(Math.floor(tenths / 10)).padStart(2, '0')}.${tenths % 10}`;
};
const level = (db: number): number => Math.max(FLOOR_DB, Math.min(0, db));
const dbText = (db: number): string =>
  db <= FLOOR_DB ? '≤ −60 dBFS' : `${level(db).toFixed(1)} dBFS`;

// A refresh is a device enumeration only. Capture always needs a click on Record.
export const micTestNav = (ctx: Ctx): HTMLButtonElement => NavRow({
  icon: 'mic',
  title: 'test.title',
  desc: 'test.desc',
  onclick: () => {
    store.micTest = idleMicTest;
    ctx.go('micTest');
    post({ type: 'micTestRefresh' });
  },
});

const preferred = (inputs: MixerDevice[]): MixerDevice | undefined =>
  inputs.find((d) => d.ownMic) ?? inputs.find((d) => d.pairedMic) ?? inputs[0];

export const createMicTest = (ctx: Ctx): Page => {
  let selected = '';
  let inputs: MixerDevice[] = [];
  let input!: HTMLSelectElement;
  let refresh!: HTMLButtonElement;
  let empty!: HTMLParagraphElement;
  let panel!: HTMLElement;
  let status!: HTMLSpanElement;
  let elapsed!: HTMLSpanElement;
  let total!: HTMLSpanElement;
  let progress!: HTMLProgressElement;
  let meter!: HTMLDivElement;
  let signal!: HTMLSpanElement;
  let maximum!: HTMLSpanElement;
  let record!: HTMLButtonElement;
  let recordLabel!: HTMLSpanElement;
  let play!: HTMLButtonElement;
  let playLabel!: HTMLSpanElement;
  let clear!: HTMLButtonElement;
  let warning!: HTMLDivElement;
  let error!: HTMLSpanElement;
  let privacy!: HTMLButtonElement;

  const reset = (): void => {
    store.micTest = idleMicTest;
    post({ type: 'micTestClear' });
  };
  const available = (): boolean => inputs.some((d) => d.id === selected);
  const el = (
    <div class="wp-page wp-test">
      <section class="wp-group">
        <h2 class="wp-group__title">
          <label l:text="test.input" id="test-input-label" />
          <button
            type="button"
            class="wp-btn wp-btn--subtle"
            ref={refresh}
            onclick={() => {
              post({ type: 'micTestRefresh' });
            }}
          >
            <Icon name="cycle" />
            <span l:text="test.refresh" />
          </button>
        </h2>
        <select
          aria-labelledby="test-input-label"
          class="wp-test__input wp-focusable"
          ref={input}
          onchange={() => {
            if (input.value && selected !== input.value) {
              selected = input.value;
              reset();
              ctx.update('micTest');
            }
          }}
        />
        <p class="wp-group__foot" role="status" l:text="test.none" hidden ref={empty} />
      </section>
      <section class="wp-card wp-test__panel" ref={panel}>
        <div class="wp-test__state" role="status">
          <Icon name="mic" />
          <span ref={status} />
        </div>
        <div class="wp-test__clock">
          <span ref={elapsed} />
          <span class="wp-test__total" ref={total} />
        </div>
        <progress class="wp-test__progress" l:aria-label="test.progress" ref={progress} />
        <div class="wp-test__levels">
          <div class="wp-test__readout">
            <span l:text="test.level" />
            <span ref={signal} />
          </div>
          <div
            class="wp-test__meter"
            role="meter"
            l:aria-label="test.level"
            aria-valuemin="-60"
            aria-valuemax="0"
            ref={meter}
          />
          <div class="wp-test__readout">
            <span l:text="test.max" />
            <span ref={maximum} />
          </div>
        </div>
        <div class="wp-test__controls">
          <button
            type="button"
            class="wp-btn wp-btn--primary wp-btn--lg"
            ref={record}
            onclick={() => {
              const { status } = store.micTest;
              if (status === 'opening' || status === 'recording') {
                post({ type: 'micTestStop' });
              } else if (available() && status !== 'playing') {
                post({ type: 'micTestRecord', id: selected });
              }
            }}
          >
            <span class="wp-test__record" aria-hidden="true" />
            <span ref={recordLabel} />
          </button>
          <button
            type="button"
            class="wp-btn wp-btn--secondary wp-btn--lg"
            ref={play}
            onclick={() => {
              post({ type: store.micTest.status === 'playing' ? 'micTestStop' : 'micTestPlay' });
            }}
          >
            <span class="wp-test__play" aria-hidden="true" />
            <span ref={playLabel} />
          </button>
          <button
            type="button"
            class="wp-iconbtn"
            ref={clear}
            l:aria-label="test.clear"
            onclick={() => {
              reset();
              ctx.update('mixer', 'micTest');
            }}
          >
            <Icon name="trash" />
          </button>
        </div>
        <p class="wp-group__foot" l:text="test.output" />
      </section>
      <div class="wp-group" ref={warning} hidden>
        <p class="wp-note wp-note--warning" role="alert">
          <Icon name="warning" />
          <span ref={error} />
        </p>
        <button
          type="button"
          class="wp-btn wp-btn--secondary"
          l:text="test.privacy"
          ref={privacy}
          onclick={() => {
            post({ type: 'micTestPrivacy' });
          }}
        />
      </div>
      <p class="wp-group__foot" l:text="test.hint" />
      {Note({ label: 'test.private' })}
    </div>
  ) as HTMLDivElement;

  const renderTest = (): void => {
    const test = store.micTest;
    const opening = test.status === 'opening';
    const recording = test.status === 'recording';
    const capturing = opening || recording;
    const playing = test.status === 'playing';
    const hasClip = test.durationMs > 0;
    const busy = playing || capturing;
    const position = busy ? test.elapsedMs : test.durationMs;
    const limit = playing && hasClip ? test.durationMs : LIMIT_MS;
    panel.dataset.state = test.status;
    setText(status, t(`test.${test.status}`));
    setText(elapsed, clock(position));
    setText(total, ' / ' + clock(limit));
    progress.max = limit;
    progress.value = position;
    const db = level(test.peakDb);
    meter.style.setProperty('--amount', `${(1 - db / FLOOR_DB) * 100}%`);
    setAttr(meter, 'aria-valuenow', db.toFixed(1));
    setAttr(meter, 'aria-valuetext', dbText(db));
    setText(signal, recording || playing ? dbText(db) : '—');
    setText(maximum, hasClip || recording ? dbText(test.maxDb) : '—');

    input.disabled = busy || inputs.length === 0;
    setDisabled(refresh, busy);
    setDisabled(record, playing || (!capturing && !available()));
    setText(recordLabel, t(opening ? 'home.cancel' : recording ? 'test.stop' : hasClip ? 'test.again' : 'test.record'));
    setDisabled(play, capturing || !hasClip);
    setText(playLabel, t(playing ? 'test.stop' : 'test.play'));
    setDisabled(clear, busy || !hasClip);
    setAttr(clear, 'title', t('test.clear'));
    setHidden(warning, !test.error);
    setHidden(privacy, test.error !== 'permission');
    setText(error, test.error ? t(`test.${test.error}`) : '');
  };

  // Only replace options when the endpoint list changed. A device appearing
  // during a recording must not claim the old device's sample or switch sources.
  const renderDevices = (): void => {
    const next = store.mixer.devices.filter((d) => d.flow === 'input' && d.state === 'active');
    if (next.length !== inputs.length || next.some((d, i) => d.id !== inputs[i].id || d.name !== inputs[i].name)) {
      input.replaceChildren(...next.map((d) => {
        const option = document.createElement('option');
        option.value = d.id;
        option.textContent = d.name;

        return option;
      }));
    }
    inputs = next;
    if (!available() && selected) {
      selected = '';
      reset();
    }
    if (!selected) {
      selected = preferred(inputs)?.id ?? '';
    }
    if (input.value !== selected) {
      input.value = selected;
    }
    setHidden(empty, inputs.length > 0);
    setHidden(input, inputs.length === 0);
    renderTest();
  };

  return {
    el,
    sections: { mixer: renderDevices, micTest: renderTest },
    leave: reset,
  };
};

/**
 * Shared melodic hospital call chime synthesizer (Web Audio API).
 * Zero external audio files required.
 *
 * - 'call': 3-note chime (D5 -> F#5 -> A5) repeated twice (~2.8s total)
 * - 'recall': 3-note chime repeated three times (~3.8s total), slightly louder
 * Also triggers gentle phone vibration on supported mobile devices.
 */

export function playHospitalChime(mode: 'call' | 'recall' = 'call'): void {
  try {
    if (typeof navigator !== 'undefined' && typeof navigator.vibrate === 'function') {
      navigator.vibrate(mode === 'recall' ? [250, 100, 250, 100, 250] : [200, 100, 200]);
    }
  } catch {
    // Ignore vibration errors on unsupported browsers
  }

  try {
    const AudioCtx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
    if (!AudioCtx) return;

    const ctx = new AudioCtx();
    const notes = [587.33, 739.99, 880.00]; // D5, F#5, A5 (warm major triad)
    const repeats = mode === 'recall' ? 3 : 2;
    const peakGain = mode === 'recall' ? 0.30 : 0.24;
    const noteSpacing = 0.22;
    const phraseGap = 0.42;
    const noteDuration = 0.55;

    let cursor = ctx.currentTime + 0.02;

    for (let r = 0; r < repeats; r++) {
      notes.forEach((freq, idx) => {
        const osc = ctx.createOscillator();
        const gain = ctx.createGain();
        const start = cursor + idx * noteSpacing;
        const end = start + noteDuration;

        osc.type = 'sine';
        osc.frequency.setValueAtTime(freq, start);

        gain.gain.setValueAtTime(0.0001, start);
        gain.gain.linearRampToValueAtTime(peakGain, start + 0.03);
        gain.gain.exponentialRampToValueAtTime(0.001, end);

        osc.connect(gain);
        gain.connect(ctx.destination);
        osc.start(start);
        osc.stop(end + 0.02);
      });

      cursor += notes.length * noteSpacing + phraseGap;
    }

    const totalMs = Math.ceil((cursor - ctx.currentTime + 0.6) * 1000);
    setTimeout(() => {
      try {
        ctx.close();
      } catch {
        // Ignore close errors
      }
    }, totalMs);
  } catch {
    // Audio playback gracefully handled if browser autoplay policy blocks sound
  }
}

// Scanner abstraction (Slice 7, S-E6.1/S-E11.21) — one pipeline for every
// scan source the web platform actually allows:
//  - keyboard wedge / Bluetooth HID: rapid keystrokes ending in Enter,
//    captured at window level (not focus-dependent);
//  - camera: BarcodeDetector where the browser ships it (Chrome/Android);
//    permission-denied or unsupported falls back to wedge/manual — no
//    invented vendor SDK, no ZXing dependency bundled;
//  - Bluetooth SPP: NOT available to web pages (Web Bluetooth is GATT
//    only) — SPP scanners must present as HID; stated, not faked.
// Parsing mirrors the backend (Catalog Gs1Parser + embedded EAN-13):
// GS1 element strings, weight/price-embedded, plain barcode/PLU.
// Duplicate guard + beep/vibrate feedback live here so every task
// (receive/count/pick/dispatch/price-check/register) behaves the same.

export type ParsedScan = {
  raw: string;
  kind: 'GS1' | 'EMBEDDED_WEIGHT' | 'EMBEDDED_PRICE' | 'PLAIN';
  /** Lookup code to send to Catalog (GTIN/EAN-13 for GS1, raw otherwise). */
  lookupCode: string;
  batchLot: string | null;
  expiryDate: string | null; // ISO yyyy-mm-dd
  serial: string | null;
  /** Embedded weight in kg / GS1 net weight kg. */
  quantity: number | null;
  embeddedPrice: number | null;
};

function gs1Expiry(yymmdd: string): string | null {
  if (!/^\d{6}$/.test(yymmdd)) return null;
  const yy = Number(yymmdd.slice(0, 2));
  const mm = Number(yymmdd.slice(2, 4));
  let dd = Number(yymmdd.slice(4, 6));
  if (mm < 1 || mm > 12) return null;
  if (dd === 0) dd = new Date(Date.UTC(2000 + yy, mm, 0)).getUTCDate();
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${2000 + yy}-${pad(mm)}-${pad(dd)}`;
}

const GS1_FIXED: Record<string, number> = {
  '01': 14, '11': 6, '12': 6, '13': 6, '15': 6, '16': 6, '17': 6,
  '20': 2, '31': 6, '32': 6, '33': 6, '34': 6, '35': 6, '36': 6,
};

export function parseGs1(rawInput: string): ParsedScan | null {
  let raw = rawInput.trim();
  // Symbology identifiers from wedge/camera decoders.
  raw = raw.replace(/^\](C1|d2|Q3|e0)/, '');
  const fields = new Map<string, string>();
  if (raw.includes('(')) {
    const re = /\((\d{2,4})\)([^(]*)/g;
    let m: RegExpExecArray | null;
    let any = false;
    while ((m = re.exec(raw)) !== null) {
      fields.set(m[1], m[2].replace(/\u001d/g, ''));
      any = true;
    }
    if (!any) return null;
  } else if (/^01\d{14}/.test(raw)) {
    let rest = raw;
    while (rest.length >= 2) {
      const ai4 = rest.slice(0, 4);
      const ai2 = rest.slice(0, 2);
      if (/^310\d$/.test(ai4)) {
        fields.set(ai4, rest.slice(4, 10));
        rest = rest.slice(10);
      } else if (GS1_FIXED[ai2] !== undefined) {
        const len = GS1_FIXED[ai2];
        fields.set(ai2, rest.slice(2, 2 + len));
        rest = rest.slice(2 + len);
      } else if (['10', '21', '37', '30'].includes(ai2)) {
        const sep = rest.indexOf('\u001d', 2);
        if (sep === -1) {
          fields.set(ai2, rest.slice(2));
          rest = '';
        } else {
          fields.set(ai2, rest.slice(2, sep));
          rest = rest.slice(sep + 1);
        }
      } else {
        break;
      }
      rest = rest.replace(/^\u001d/, '');
    }
  } else {
    return null;
  }
  const gtin = fields.get('01');
  if (!gtin || !/^\d{14}$/.test(gtin)) return null;
  const ean13 = gtin.startsWith('0') ? gtin.slice(1) : gtin;
  let quantity: number | null = null;
  for (const [ai, value] of fields) {
    const wm = /^310(\d)$/.exec(ai);
    if (wm) quantity = Number(value) / 10 ** Number(wm[1]);
  }
  if (fields.has('37')) quantity = Number(fields.get('37'));
  return {
    raw: rawInput,
    kind: 'GS1',
    lookupCode: ean13,
    batchLot: fields.get('10') ?? null,
    expiryDate: gs1Expiry(fields.get('17') ?? fields.get('15') ?? ''),
    serial: fields.get('21') ?? null,
    quantity,
    embeddedPrice: null,
  };
}

/** Embedded EAN-13 (Slice 4): prefix 21 = weight grams, 22 = price paise,
 * digits 3-7 = PLU, digits 8-12 = value, digit 13 = check. */
export function parseEmbedded(raw: string): ParsedScan | null {
  if (!/^\d{13}$/.test(raw)) return null;
  const prefix = raw.slice(0, 2);
  if (prefix !== '21' && prefix !== '22') return null;
  const plu = String(Number(raw.slice(2, 7)));
  const value = Number(raw.slice(7, 12));
  return {
    raw,
    kind: prefix === '21' ? 'EMBEDDED_WEIGHT' : 'EMBEDDED_PRICE',
    lookupCode: plu,
    batchLot: null,
    expiryDate: null,
    serial: null,
    quantity: prefix === '21' ? value / 1000 : null,
    embeddedPrice: prefix === '22' ? value / 100 : null,
  };
}

export function parseScan(rawInput: string): ParsedScan {
  const raw = rawInput.trim();
  return (
    parseGs1(raw) ??
    parseEmbedded(raw) ?? {
      raw,
      kind: 'PLAIN',
      lookupCode: raw,
      batchLot: null,
      expiryDate: null,
      serial: null,
      quantity: null,
      embeddedPrice: null,
    }
  );
}

/** Keyboard-wedge detector: a burst of keys faster than human typing,
 * terminated by Enter. Feed it window keydown events; it emits the scan
 * string. Slow typing (manual entry in a field) never triggers it. */
export class WedgeDetector {
  private buffer = '';
  private lastAt = 0;
  constructor(
    private readonly onScan: (code: string) => void,
    private readonly maxGapMs = 50,
    private readonly minLength = 4,
  ) {}

  feed(key: string, now: number = Date.now()): boolean {
    if (key === 'Enter') {
      const code = this.buffer;
      this.buffer = '';
      if (code.length >= this.minLength) {
        this.onScan(code);
        return true;
      }
      return false;
    }
    if (key.length !== 1) return false;
    if (now - this.lastAt > this.maxGapMs) this.buffer = '';
    this.lastAt = now;
    this.buffer += key;
    return false;
  }
}

/** Same code re-scanned inside the window is a duplicate (double-read),
 * unless the task explicitly allows continuous identical scans. */
export class DuplicateGuard {
  private lastCode = '';
  private lastAt = 0;
  constructor(private readonly windowMs = 1200) {}
  accept(code: string, now: number = Date.now()): boolean {
    if (code === this.lastCode && now - this.lastAt < this.windowMs) {
      return false;
    }
    this.lastCode = code;
    this.lastAt = now;
    return true;
  }
}

export function scanFeedback(ok: boolean): void {
  try {
    if (typeof navigator !== 'undefined' && 'vibrate' in navigator) {
      navigator.vibrate(ok ? 60 : [80, 60, 80]);
    }
    const AudioCtor =
      typeof window !== 'undefined'
        ? window.AudioContext ??
          (window as unknown as { webkitAudioContext?: typeof AudioContext })
            .webkitAudioContext
        : undefined;
    if (AudioCtor) {
      const ctx = new AudioCtor();
      const osc = ctx.createOscillator();
      osc.frequency.value = ok ? 1320 : 330;
      osc.connect(ctx.destination);
      osc.start();
      osc.stop(ctx.currentTime + (ok ? 0.08 : 0.2));
    }
  } catch {
    // Feedback is best-effort; never block the scan.
  }
}

type BarcodeDetectorLike = {
  detect: (source: CanvasImageSource) => Promise<{ rawValue: string }[]>;
};

export function cameraScanSupported(): boolean {
  return (
    typeof window !== 'undefined' &&
    'BarcodeDetector' in window &&
    typeof navigator !== 'undefined' &&
    !!navigator.mediaDevices?.getUserMedia
  );
}

/** Start camera scanning into a <video> element. Returns a stop function.
 * Throws with a plain reason on permission denial / unsupported so the UI
 * can fall back to wedge/manual entry. Torch is applied when the track
 * advertises it. */
export async function startCameraScan(
  video: HTMLVideoElement,
  onScan: (code: string) => void,
  options: { torch?: boolean } = {},
): Promise<() => void> {
  if (!cameraScanSupported()) {
    throw new Error(
      'Camera scanning is not supported in this browser — use a wedge/Bluetooth HID scanner or type the code.',
    );
  }
  let stream: MediaStream;
  try {
    stream = await navigator.mediaDevices.getUserMedia({
      video: { facingMode: 'environment' },
      audio: false,
    });
  } catch {
    throw new Error(
      'Camera permission was denied — allow the camera, or use a wedge/Bluetooth HID scanner or type the code.',
    );
  }
  const track = stream.getVideoTracks()[0];
  if (options.torch && track) {
    try {
      await track.applyConstraints({
        advanced: [{ torch: true } as MediaTrackConstraintSet],
      });
    } catch {
      // Torch not available on this device; scanning continues.
    }
  }
  video.srcObject = stream;
  await video.play();
  const Detector = (
    window as unknown as {
      BarcodeDetector: new (opts?: {
        formats?: string[];
      }) => BarcodeDetectorLike;
    }
  ).BarcodeDetector;
  const detector = new Detector({
    formats: ['ean_13', 'ean_8', 'upc_a', 'code_128', 'code_39', 'qr_code', 'data_matrix'],
  });
  let stopped = false;
  const loop = async () => {
    while (!stopped) {
      try {
        const codes = await detector.detect(video);
        if (codes.length > 0 && codes[0].rawValue) onScan(codes[0].rawValue);
      } catch {
        // Frame not ready; keep scanning.
      }
      await new Promise((r) => setTimeout(r, 250));
    }
  };
  void loop();
  return () => {
    stopped = true;
    stream.getTracks().forEach((t) => t.stop());
    video.srcObject = null;
  };
}

export const BLUETOOTH_NOTE =
  'Bluetooth scanners must present as HID (keyboard) to a web page — Web Bluetooth is GATT-only and cannot speak SPP serial. Pair the scanner in HID mode; it then arrives through the same wedge pipeline.';

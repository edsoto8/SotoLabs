import { parseText, type ParseOptions } from '../core/parser';
import { decodeBytes } from './decode';

/** Parses CSV text or a file off the main thread. */

export interface ParseRequest {
  text?: string;
  file?: File;
  options: ParseOptions;
}

export type ParseMessage =
  | { type: 'progress'; label: string }
  | {
      type: 'result';
      result: ReturnType<typeof parseText>;
      parseMs: number;
      sizeBytes: number;
      encoding: string;
    }
  | { type: 'error'; message: string };

const ctx = self as unknown as {
  onmessage: ((e: MessageEvent<ParseRequest>) => void) | null;
  postMessage(message: ParseMessage, transfer?: Transferable[]): void;
};

ctx.onmessage = async e => {
  const { text, file, options } = e.data;
  try {
    const started = performance.now();
    let source: string;
    let sizeBytes: number;
    let encoding = 'UTF-8';
    if (file) {
      ctx.postMessage({ type: 'progress', label: `Reading ${file.name}…` });
      const decoded = decodeBytes(new Uint8Array(await file.arrayBuffer()));
      source = decoded.text;
      encoding = decoded.encoding;
      sizeBytes = file.size;
    } else {
      source = text ?? '';
      sizeBytes = new TextEncoder().encode(source).length;
    }

    ctx.postMessage({ type: 'progress', label: 'Parsing and detecting column types…' });
    const result = parseText(source, options);

    // Hand the typed arrays over without copying them.
    const transfer: Transferable[] = [];
    for (const column of result.dataset.columns) {
      transfer.push(column.nulls.buffer as ArrayBuffer);
      if (column.num) transfer.push(column.num.buffer as ArrayBuffer);
    }
    ctx.postMessage(
      { type: 'result', result, parseMs: performance.now() - started, sizeBytes, encoding },
      transfer,
    );
  } catch (error) {
    ctx.postMessage({ type: 'error', message: error instanceof Error ? error.message : String(error) });
  }
};

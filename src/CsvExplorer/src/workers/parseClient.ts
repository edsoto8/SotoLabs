import type { ParseOptions, ParseResult } from '../core/parser';
import { parseText } from '../core/parser';
import type { ParseMessage, ParseRequest } from './parse.worker';

export interface ParseOutcome extends ParseResult {
  parseMs: number;
  sizeBytes: number;
  encoding: string;
}

export interface ParseJob {
  promise: Promise<ParseOutcome>;
  /** Stops parsing (terminates the worker). The promise rejects with CancelledError. */
  cancel(): void;
}

export class CancelledError extends Error {
  constructor() {
    super('Cancelled');
    this.name = 'CancelledError';
  }
}

/** Parses in a Web Worker so the page stays responsive; falls back to the main thread. */
export function startParse(input: { text?: string; file?: File }, options: ParseOptions, onProgress?: (label: string) => void): ParseJob {
  if (typeof Worker === 'undefined') {
    const started = performance.now();
    const promise = (input.file ? input.file.text() : Promise.resolve(input.text ?? '')).then(text => ({
      ...parseText(text, options),
      parseMs: performance.now() - started,
      sizeBytes: text.length,
      encoding: 'UTF-8',
    }));
    return { promise, cancel: () => undefined };
  }

  const worker = new Worker(new URL('./parse.worker.ts', import.meta.url), { type: 'module' });
  let rejectFn: (e: Error) => void = () => undefined;
  const promise = new Promise<ParseOutcome>((resolve, reject) => {
    rejectFn = reject;
    worker.onmessage = (e: MessageEvent<ParseMessage>) => {
      const message = e.data;
      if (message.type === 'progress') onProgress?.(message.label);
      else {
        worker.terminate();
        if (message.type === 'result') {
          resolve({ ...message.result, parseMs: message.parseMs, sizeBytes: message.sizeBytes, encoding: message.encoding });
        } else reject(new Error(message.message));
      }
    };
    worker.onerror = e => {
      worker.terminate();
      reject(new Error(e.message || 'The parser stopped unexpectedly.'));
    };
  });
  const request: ParseRequest = { text: input.text, file: input.file, options };
  worker.postMessage(request);
  return {
    promise,
    cancel() {
      worker.terminate();
      rejectFn(new CancelledError());
    },
  };
}

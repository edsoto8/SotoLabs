/** Small inline SVG icon set (stroke icons on a 16×16 grid). */

const PATHS: Record<string, string> = {
  plus: 'M8 3v10M3 8h10',
  file: 'M4 1.5h5l3 3v10H4zM9 1.5v3h3',
  upload: 'M8 11V2.5M4.5 6 8 2.5 11.5 6M2.5 11v2.5h11V11',
  download: 'M8 2.5V11M4.5 7.5 8 11l3.5-3.5M2.5 11v2.5h11V11',
  clipboard: 'M5.5 2.5h5v2h-5zM5.5 3.5H3.5v10h9v-10h-2',
  copy: 'M5.5 5.5h8v8h-8zM2.5 10.5v-8h8',
  database: 'M2.5 4c0-1.1 2.5-2 5.5-2s5.5.9 5.5 2-2.5 2-5.5 2-5.5-.9-5.5-2zM2.5 4v8c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2V4M2.5 8c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2',
  undo: 'M5 3.5 2.5 6 5 8.5M2.5 6h7a4 4 0 0 1 0 8H6',
  redo: 'M11 3.5 13.5 6 11 8.5M13.5 6h-7a4 4 0 0 0 0 8H10',
  settings: 'M8 5.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5zM8 1v2M8 13v2M1 8h2M13 8h2M3 3l1.4 1.4M11.6 11.6 13 13M3 13l1.4-1.4M11.6 4.4 13 3',
  maximize: 'M2.5 6V2.5H6M10 2.5h3.5V6M13.5 10v3.5H10M6 13.5H2.5V10',
  minimize: 'M6 2.5V6H2.5M13.5 6H10V2.5M10 13.5V10h3.5M2.5 10H6v3.5',
  search: 'M7 2.5a4.5 4.5 0 1 0 0 9 4.5 4.5 0 0 0 0-9zM10.5 10.5 14 14',
  x: 'M3.5 3.5l9 9M12.5 3.5l-9 9',
  filter: 'M2 3h12l-4.5 5.5V13l-3 1.5v-6z',
  columns: 'M2.5 2.5h11v11h-11zM6.2 2.5v11M9.8 2.5v11',
  chevronDown: 'M4 6l4 4 4-4',
  chevronLeft: 'M10 4 6 8l4 4',
  chevronRight: 'M6 4l4 4-4 4',
  chevronsLeft: 'M8 4 4 8l4 4M12 4 8 8l4 4',
  chevronsRight: 'M4 4l4 4-4 4M8 4l4 4-4 4',
  trash: 'M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 9h5.8l.6-9',
  eye: 'M1.5 8S4 3.5 8 3.5 14.5 8 14.5 8 12 12.5 8 12.5 1.5 8 1.5 8zM8 6a2 2 0 1 0 0 4 2 2 0 0 0 0-4z',
  eyeOff: 'M2 2l12 12M6.6 6.6a2 2 0 0 0 2.8 2.8M4.2 4.6C2.6 5.8 1.5 8 1.5 8S4 12.5 8 12.5c1.3 0 2.4-.4 3.4-1M7 3.6c.3 0 .7-.1 1-.1 4 0 6.5 4.5 6.5 4.5s-.6 1.1-1.6 2.2',
  pin: 'M6 2h4M7 2v4.5L4.5 9h7L9 6.5V2M8 9v5',
  arrowUp: 'M8 13V3M4 7l4-4 4 4',
  arrowDown: 'M8 3v10M4 9l4 4 4-4',
  arrowLeft: 'M13 8H3M7 4 3 8l4 4',
  arrowRight: 'M3 8h10M9 4l4 4-4 4',
  play: 'M4.5 2.5v11l9-5.5z',
  stop: 'M3.5 3.5h9v9h-9z',
  history: 'M2.5 8a5.5 5.5 0 1 0 1.6-3.9M2.5 2.5v3h3M8 5v3l2 1.5',
  table: 'M2 3h12v10H2zM2 6.5h12M2 10h12M6 3v10',
  chart: 'M2.5 13.5h11M4 11V8M7 11V4.5M10 11V6.5M13 11V9',
  code: 'M5.5 4.5 2 8l3.5 3.5M10.5 4.5 14 8l-3.5 3.5',
  wand: 'M2.5 13.5l8-8M9 3l1 2 2 1-2 1-1 2-1-2-2-1 2-1zM12.5 9.5l.5 1 1 .5-1 .5-.5 1-.5-1-1-.5 1-.5z',
  sigma: 'M12 3H4l4.5 5L4 13h8',
  pivot: 'M2.5 2.5h11v11h-11zM2.5 6h11M6 2.5v11M8.5 9h3M8.5 11h3',
  profile: 'M2.5 13.5V9M6 13.5V5M9.5 13.5V7.5M13 13.5V2.5',
  sun: 'M8 5a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM8 1v1.5M8 13.5V15M1 8h1.5M13.5 8H15M3 3l1 1M12 12l1 1M3 13l1-1M12 4l1-1',
  moon: 'M13 9.5A5.5 5.5 0 0 1 6.5 3a5.5 5.5 0 1 0 6.5 6.5z',
  info: 'M8 1.5a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13zM8 7v4.5M8 4.5v.5',
  alert: 'M8 2 1.5 13.5h13zM8 6.5v3.5M8 11.8v.4',
  check: 'M3 8.5 6.5 12 13 4.5',
  keyboard: 'M1.5 4h13v8h-13zM4 6.5h.5M6.5 6.5H7M9 6.5h.5M11.5 6.5h.5M4.5 9.5h7',
  panel: 'M2 2.5h12v11H2zM6 2.5v11',
  lock: 'M4 7h8v6.5H4zM5.5 7V5a2.5 2.5 0 0 1 5 0v2',
  sliders: 'M3 4h10M3 8h10M3 12h10M6 2.5v3M10 6.5v3M5 10.5v3',
  rows: 'M2.5 3h11M2.5 6.3h11M2.5 9.7h11M2.5 13h11',
  card: 'M2.5 2.5h11v11h-11zM2.5 5.5h11M5 8h6M5 10.5h4',
  image: 'M2 3h12v10H2zM2 11l3.5-3.5 3 3 2-2L14 12M10.5 5.5h.01',
  home: 'M2 7.5 8 2.5l6 5M3.5 6.5v7h9v-7',
  external: 'M9.5 2.5h4v4M13.5 2.5 7.5 8.5M11.5 9v4.5h-9v-9H7',
  refresh: 'M13.5 8a5.5 5.5 0 1 1-1.6-3.9M13.5 2.5v3h-3',
};

export type IconName = keyof typeof PATHS;

export function Icon({ name, size = 16, title }: { name: IconName; size?: number; title?: string }) {
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 16 16"
      fill="none"
      stroke="currentColor"
      stroke-width="1.4"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden={title ? undefined : 'true'}
      role={title ? 'img' : undefined}
      focusable="false"
    >
      {title && <title>{title}</title>}
      <path d={PATHS[name]} />
    </svg>
  );
}

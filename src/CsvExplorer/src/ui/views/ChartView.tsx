import { Chart, registerables, type ChartConfiguration } from 'chart.js';
import { useEffect, useMemo, useRef, useState } from 'preact/hooks';
import { AGGREGATE_FNS, AGGREGATE_LABELS, aggregateApplies, type AggregateFn } from '../../core/aggregate';
import {
  buildChartData,
  CHART_TYPES,
  ChartConfigError,
  DEFAULT_CHART,
  MAX_SLICES,
  suggestCharts,
  type CategorySort,
  type ChartConfig,
  type ChartData,
  type ChartType,
  type DateGrouping,
} from '../../core/chartData';
import { formatCount, formatDate, formatNumber, formatStat } from '../../core/format';
import type { Dataset } from '../../core/types';
import { notify, store } from '../../state/app';
import { createStore, useSelector } from '../../state/store';
import { Icon } from '../components/Icon';
import { safeFileName } from '../../core/export';
import { download } from '../util';
import { ScopeToggle, useScopeRows } from './GroupByView';
import { Workspace } from './Workspace';

/** Visualizations: a chart builder on top of Chart.js (loaded only when this tab opens). */

Chart.register(...registerables);

interface ChartState {
  config: ChartConfig;
  scope: 'filtered' | 'all';
  showTable: boolean;
  /** Dataset the config was made for; a new dataset gets fresh suggestions. */
  datasetName: string | null;
}

const local = createStore<ChartState>({ config: DEFAULT_CHART, scope: 'filtered', showTable: false, datasetName: null });

function cssVar(name: string): string {
  return getComputedStyle(document.documentElement).getPropertyValue(name).trim();
}

function palette() {
  return {
    series: Array.from({ length: 8 }, (_, i) => cssVar(`--series-${i + 1}`)),
    text: cssVar('--text'),
    muted: cssVar('--muted'),
    grid: cssVar('--chart-grid'),
    surface: cssVar('--surface'),
    font: cssVar('--font'),
  };
}

function needsY(type: ChartType) {
  return type !== 'histogram';
}

function xLabelFor(type: ChartType) {
  if (type === 'scatter') return 'Horizontal axis (X)';
  if (type === 'histogram') return 'Column';
  if (type === 'pie' || type === 'donut') return 'Slices';
  return 'Categories';
}

function columnAllowed(type: ChartType, role: 'x' | 'y', columnType: string) {
  if (type === 'histogram' && role === 'x') return columnType === 'number' || columnType === 'date';
  if (type === 'scatter') return columnType === 'number' || columnType === 'date';
  return true;
}

function buildConfig(data: ChartData, type: ChartType): ChartConfiguration {
  const p = palette();
  const font = { family: p.font, size: 12 };
  type TickFormat = (v: string | number) => string;
  // Category axes keep Chart.js's default label callback; only value axes format numbers.
  const axis = (title: string, format?: TickFormat) => ({
    title: { display: !!title, text: title, color: p.muted, font },
    ticks: { color: p.muted, font, maxRotation: 45, autoSkip: true, ...(format ? { callback: format } : {}) },
    grid: { color: p.grid, drawTicks: false },
    border: { color: p.grid },
  });
  const valueTicks = (title: string, isDate = false) =>
    axis(title, isDate ? v => formatDate(Number(v)) : v => formatStat(Number(v), 2));
  const tooltip = {
    backgroundColor: p.surface,
    titleColor: p.text,
    bodyColor: p.text,
    borderColor: p.grid,
    borderWidth: 1,
    titleFont: { ...font, weight: 'bold' as const },
    bodyFont: font,
    padding: 8,
  };
  const base = {
    responsive: true,
    maintainAspectRatio: false,
    animation: { duration: 250 },
    plugins: { legend: { display: false }, tooltip },
  };

  if (data.kind === 'histogram') {
    return {
      type: 'bar',
      data: {
        labels: data.bins.map(b => b.label),
        datasets: [{ label: 'Rows', data: data.bins.map(b => b.count), backgroundColor: p.series[0], borderRadius: 2, barPercentage: 1, categoryPercentage: 0.96 }],
      },
      options: { ...base, scales: { x: axis(data.label), y: valueTicks('Rows') } },
    };
  }
  if (data.kind === 'scatter') {
    return {
      type: 'scatter',
      data: {
        datasets: [
          {
            label: `${data.yLabel} vs ${data.xLabel}`,
            data: data.points,
            backgroundColor: p.series[0] + 'b3',
            borderColor: p.surface,
            borderWidth: 1,
            pointRadius: data.points.length > 2000 ? 3 : 4,
            pointHoverRadius: 6,
          },
        ],
      },
      options: {
        ...base,
        plugins: {
          ...base.plugins,
          tooltip: {
            ...tooltip,
            callbacks: {
              label: ctx => {
                const pt = ctx.raw as { x: number; y: number };
                return `${data.xLabel}: ${data.xIsDate ? formatDate(pt.x) : formatNumber(pt.x)}, ${data.yLabel}: ${formatNumber(pt.y)}`;
              },
            },
          },
        },
        scales: { x: { ...valueTicks(data.xLabel, data.xIsDate), type: 'linear' }, y: valueTicks(data.yLabel) },
      },
    };
  }

  const values = data.values.map(v => (Number.isNaN(v) ? null : v));
  if (type === 'pie' || type === 'donut') {
    return {
      type: type === 'pie' ? 'pie' : 'doughnut',
      data: {
        labels: data.labels,
        datasets: [{ label: data.valueLabel, data: values, backgroundColor: data.labels.map((_, i) => p.series[i % 8]), borderColor: p.surface, borderWidth: 2 }],
      },
      options: { ...base, cutout: type === 'donut' ? '58%' : 0, plugins: { ...base.plugins } } as ChartConfiguration['options'],
    };
  }
  const horizontal = type === 'hbar';
  const isLine = type === 'line';
  return {
    type: isLine ? 'line' : 'bar',
    data: {
      labels: data.labels,
      datasets: [
        {
          label: data.valueLabel,
          data: values,
          backgroundColor: isLine ? p.series[0] + '22' : p.series[0],
          borderColor: p.series[0],
          borderWidth: isLine ? 2 : 0,
          borderRadius: isLine ? 0 : 4,
          maxBarThickness: 36,
          pointRadius: isLine ? (data.labels.length > 60 ? 0 : 3) : undefined,
          pointHoverRadius: 5,
          fill: isLine,
          tension: 0,
          spanGaps: true,
        } as never,
      ],
    },
    options: {
      ...base,
      indexAxis: horizontal ? 'y' : 'x',
      interaction: isLine ? { mode: 'index', intersect: false } : { mode: 'nearest', intersect: true },
      scales: horizontal
        ? { x: valueTicks(data.valueLabel), y: { ...axis(data.categoryLabel), grid: { display: false } } }
        : { x: { ...axis(data.categoryLabel), grid: { display: false } }, y: valueTicks(data.valueLabel) },
    } as ChartConfiguration['options'],
  };
}

function DataTable({ data }: { data: ChartData }) {
  const MAX = 500;
  let head: string[];
  let body: string[][];
  if (data.kind === 'histogram') {
    head = [data.label, 'Rows'];
    body = data.bins.map(b => [b.label, formatCount(b.count)]);
  } else if (data.kind === 'scatter') {
    head = [data.xLabel, data.yLabel];
    body = data.points.slice(0, MAX).map(pt => [data.xIsDate ? formatDate(pt.x) : formatNumber(pt.x), formatNumber(pt.y)]);
  } else {
    head = [data.categoryLabel, data.valueLabel];
    body = data.labels.map((l, i) => [l, Number.isNaN(data.values[i]) ? '' : formatStat(data.values[i], 2)]);
  }
  return (
    <div class="chart-table">
      <table aria-label="Chart data">
        <thead>
          <tr>
            {head.map(h => (
              <th key={h} scope="col">
                {h}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {body.slice(0, MAX).map((r, i) => (
            <tr key={i}>
              <td>{r[0]}</td>
              <td class="num">{r[1]}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function PieLegend({ data }: { data: Extract<ChartData, { kind: 'category' }> }) {
  const p = palette();
  const total = data.values.reduce((s, v) => s + (Number.isNaN(v) ? 0 : v), 0);
  return (
    <ul class="chart-legend" aria-label="Legend" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
      {data.labels.map((label, i) => (
        <li key={label}>
          <span class="swatch" style={{ background: p.series[i % 8] }} aria-hidden="true" />
          {label} <span class="muted">{total ? `${((data.values[i] / total) * 100).toFixed(1)}%` : ''}</span>
        </li>
      ))}
    </ul>
  );
}

function ChartCanvas({ data, type, theme, canvasRef }: { data: ChartData; type: ChartType; theme: string; canvasRef: { current: HTMLCanvasElement | null } }) {
  const chart = useRef<Chart | null>(null);
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    chart.current?.destroy();
    chart.current = new Chart(canvas, buildConfig(data, type));
    return () => {
      chart.current?.destroy();
      chart.current = null;
    };
  }, [data, type, theme]);
  return (
    <div class="chart-box">
      <canvas ref={canvasRef} role="img" aria-label={describe(data, type)} />
    </div>
  );
}

function describe(data: ChartData, type: ChartType): string {
  const name = CHART_TYPES.find(t => t.type === type)?.label ?? 'Chart';
  if (data.kind === 'histogram') return `${name} of ${data.label} with ${data.bins.length} bins`;
  if (data.kind === 'scatter') return `${name} of ${data.yLabel} against ${data.xLabel}, ${data.points.length} points`;
  return `${name} chart of ${data.valueLabel} by ${data.categoryLabel}, ${data.labels.length} categories`;
}

function exportPng(canvas: HTMLCanvasElement | null, name: string) {
  if (!canvas) return;
  const out = document.createElement('canvas');
  out.width = canvas.width;
  out.height = canvas.height;
  const ctx = out.getContext('2d')!;
  ctx.fillStyle = palette().surface || '#ffffff';
  ctx.fillRect(0, 0, out.width, out.height);
  ctx.drawImage(canvas, 0, 0);
  out.toBlob(blob => {
    if (!blob) return notify('Could not create the image.', 'error');
    download(`${safeFileName(name)}.png`, blob, 'image/png');
  }, 'image/png');
}

function useResolvedTheme() {
  const [theme, setTheme] = useState(() => document.documentElement.dataset.theme ?? 'light');
  useEffect(() => {
    const observer = new MutationObserver(() => setTheme(document.documentElement.dataset.theme ?? 'light'));
    observer.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
    return () => observer.disconnect();
  }, []);
  return theme;
}

function ensureConfig(dataset: Dataset) {
  const state = local.get();
  const valid = state.config.xId && dataset.columns.some(c => c.id === state.config.xId);
  if (state.datasetName !== dataset.name || !valid) {
    const first = suggestCharts(dataset, 1)[0];
    local.set({ config: first ? first.config : DEFAULT_CHART, datasetName: dataset.name });
  }
}

export default function ChartView() {
  const dataset = useSelector(store, s => s.dataset);
  const { config, scope, showTable } = useSelector(local, s => s);
  const rows = useScopeRows(scope);
  const theme = useResolvedTheme();
  const canvasRef = useRef<HTMLCanvasElement | null>(null);

  useEffect(() => {
    if (dataset) ensureConfig(dataset);
  }, [dataset]);

  const suggestions = useMemo(() => (dataset ? suggestCharts(dataset) : []), [dataset]);
  const result = useMemo(() => {
    if (!dataset) return null;
    try {
      return { data: buildChartData(dataset, rows, config), error: null };
    } catch (e) {
      return { data: null, error: e instanceof ChartConfigError ? e.message : `Could not build the chart: ${e instanceof Error ? e.message : e}` };
    }
  }, [dataset, rows, config]);

  if (!dataset) return null;
  const set = (patch: Partial<ChartConfig>) => local.set(s => ({ config: { ...s.config, ...patch } }));
  const x = dataset.columns.find(c => c.id === config.xId) ?? null;
  const y = dataset.columns.find(c => c.id === config.yId) ?? null;
  const isCategory = config.type !== 'scatter' && config.type !== 'histogram';
  const data = result?.data ?? null;

  const changeType = (type: ChartType) => {
    const patch: Partial<ChartConfig> = { type };
    if (!x || !columnAllowed(type, 'x', x.type)) patch.xId = dataset.columns.find(c => columnAllowed(type, 'x', c.type))?.id ?? null;
    if (type === 'scatter' && (!y || !columnAllowed(type, 'y', y.type))) {
      patch.yId = dataset.columns.find(c => c.type === 'number' && c.id !== (patch.xId ?? config.xId))?.id ?? null;
    }
    set(patch);
  };

  const side = (
    <div class="panel-section">
      <h3>Chart</h3>
      <label class="field">
        <span class="field-label">Chart type</span>
        <select class="select small" value={config.type} onChange={e => changeType(e.currentTarget.value as ChartType)}>
          {CHART_TYPES.map(t => (
            <option key={t.type} value={t.type}>
              {t.label}
            </option>
          ))}
        </select>
      </label>
      <label class="field">
        <span class="field-label">{xLabelFor(config.type)}</span>
        <select class="select small" value={config.xId ?? ''} onChange={e => set({ xId: e.currentTarget.value || null })}>
          <option value="">Choose a column…</option>
          {dataset.columns
            .filter(c => columnAllowed(config.type, 'x', c.type))
            .map(c => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
        </select>
      </label>
      {isCategory && x?.type === 'date' && (
        <label class="field">
          <span class="field-label">Group dates by</span>
          <select class="select small" value={config.dateGrouping} onChange={e => set({ dateGrouping: e.currentTarget.value as DateGrouping })}>
            <option value="day">Day</option>
            <option value="month">Month</option>
            <option value="quarter">Quarter</option>
            <option value="year">Year</option>
          </select>
        </label>
      )}
      {needsY(config.type) && (
        <label class="field">
          <span class="field-label">{config.type === 'scatter' ? 'Vertical axis (Y)' : 'Value'}</span>
          <select
            class="select small"
            value={config.yId ?? ''}
            onChange={e => {
              const yId = e.currentTarget.value || null;
              const column = yId ? dataset.columns.find(c => c.id === yId) ?? null : null;
              const fn: AggregateFn = !column ? 'count' : aggregateApplies('sum', column) ? 'sum' : 'countDistinct';
              set({ yId, fn });
            }}
          >
            {config.type !== 'scatter' && <option value="">(count rows)</option>}
            {config.type === 'scatter' && <option value="">Choose a column…</option>}
            {dataset.columns
              .filter(c => columnAllowed(config.type, 'y', c.type))
              .map(c => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
          </select>
        </label>
      )}
      {isCategory && y && (
        <label class="field">
          <span class="field-label">Aggregation</span>
          <select class="select small" value={config.fn} onChange={e => set({ fn: e.currentTarget.value as AggregateFn })}>
            {AGGREGATE_FNS.filter(fn => aggregateApplies(fn, y) && !((fn === 'min' || fn === 'max') && y.type === 'text')).map(fn => (
              <option key={fn} value={fn}>
                {AGGREGATE_LABELS[fn]}
              </option>
            ))}
          </select>
        </label>
      )}
      {isCategory && config.type !== 'line' && (
        <label class="field">
          <span class="field-label">Order</span>
          <select class="select small" value={config.sort} onChange={e => set({ sort: e.currentTarget.value as CategorySort })}>
            <option value="value-desc">Largest first</option>
            <option value="value-asc">Smallest first</option>
            <option value="label">By category</option>
          </select>
        </label>
      )}
      {isCategory && config.type !== 'pie' && config.type !== 'donut' && (
        <label class="field">
          <span class="field-label">Maximum categories</span>
          <select class="select small" value={String(config.limit)} onChange={e => set({ limit: Number(e.currentTarget.value) })}>
            {[10, 25, 50, 100, 250].map(n => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </select>
        </label>
      )}
      {config.type === 'histogram' && (
        <label class="field">
          <span class="field-label">Bins</span>
          <select class="select small" value={String(config.bins)} onChange={e => set({ bins: Number(e.currentTarget.value) })}>
            {[5, 10, 20, 30, 50, 100].map(n => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </select>
        </label>
      )}
      <ScopeToggle scope={scope} onChange={s => local.set({ scope: s })} />
    </div>
  );

  return (
    <Workspace side={side}>
      <div class="chart-layout">
        {suggestions.length > 0 && (
          <div class="suggestions" aria-label="Suggested charts">
            <span class="muted" style={{ alignSelf: 'center' }}>
              <Icon name="wand" size={14} /> Suggestions:
            </span>
            {suggestions.map(s => (
              <button key={s.title} class="chip" onClick={() => local.set({ config: s.config })}>
                {s.title}
              </button>
            ))}
          </div>
        )}
        <div class="explorer-bar" style={{ padding: 0, border: 0 }}>
          <strong>{data ? describe(data, config.type) : 'Chart'}</strong>
          <span style={{ flex: 1 }} />
          <button class="btn small" aria-pressed={showTable} onClick={() => local.set({ showTable: !showTable })} disabled={!data}>
            <Icon name="table" size={14} /> {showTable ? 'Hide' : 'Show'} data table
          </button>
          <button class="btn small" disabled={!data} onClick={() => exportPng(canvasRef.current, `${dataset.name}-${config.type}-chart`)}>
            <Icon name="image" size={14} /> Export PNG
          </button>
        </div>
        {result?.error && (
          <div class="callout warn" role="status">
            {result.error}
          </div>
        )}
        {data?.kind === 'category' && data.hiddenCategories > 0 && (
          <div class="callout" role="status">
            {config.type === 'pie' || config.type === 'donut'
              ? `Showing the ${MAX_SLICES - 1} largest of ${formatCount(data.totalCategories)} slices; the other ${formatCount(data.hiddenCategories)} are combined.`
              : `Showing ${formatCount(data.labels.length)} of ${formatCount(data.totalCategories)} categories. Raise "Maximum categories" or filter the data to see more.`}
          </div>
        )}
        {data?.kind === 'scatter' && data.sampled && (
          <div class="callout" role="status">
            Showing an even sample of {formatCount(data.points.length)} of {formatCount(data.totalPoints)} points.
          </div>
        )}
        {data && (data.kind !== 'category' || data.labels.length > 0) && (data.kind !== 'histogram' || data.bins.length > 0) && (data.kind !== 'scatter' || data.points.length > 0) ? (
          <>
            <ChartCanvas data={data} type={config.type} theme={theme} canvasRef={canvasRef} />
            {data.kind === 'category' && (config.type === 'pie' || config.type === 'donut') && <PieLegend data={data} />}
            {showTable && <DataTable data={data} />}
          </>
        ) : (
          !result?.error && (
            <div class="empty-state">
              <Icon name="chart" size={32} />
              <p>{data ? 'No rows to chart. Check the filters or choose other columns.' : 'Choose a chart type and columns in the side panel, or pick a suggestion.'}</p>
            </div>
          )
        )}
      </div>
    </Workspace>
  );
}

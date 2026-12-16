import { Fragment } from 'preact';
import { useMemo, useState } from 'preact/hooks';
import { formatBytes, formatCount, formatPercent, formatStat, TYPE_BADGES, TYPE_LABELS } from '../../core/format';
import { profileColumn, type Bin, type ColumnProfile } from '../../core/stats';
import { estimateCsvSize } from '../../core/dataset';
import { createStore, useSelector } from '../../state/store';
import { store } from '../../state/app';
import { Icon } from '../components/Icon';
import { cx } from '../util';
import { Workspace } from './Workspace';

/** Column profiler and dataset overview. */

const local = createStore<{ columnId: string | null; scope: 'all' | 'filtered' }>({ columnId: null, scope: 'all' });

export function setProfileColumn(columnId: string) {
  local.set({ columnId });
}

export function Bars({ items, total, labelFor }: { items: { label: string; count: number }[]; total: number; labelFor?: (s: string) => string }) {
  const max = Math.max(1, ...items.map(i => i.count));
  return (
    <div class="bars">
      {items.map(item => (
        <div class="bar-row" key={item.label}>
          <span class={cx('bar-label', item.label === '' && 'muted')} title={item.label}>
            {labelFor ? labelFor(item.label) : item.label === '' ? '(empty)' : item.label}
          </span>
          <span class="bar-track" aria-hidden="true">
            <span class="bar-fill" style={{ width: `${(item.count / max) * 100}%`, display: 'block' }} />
          </span>
          <span class="bar-count">
            {formatCount(item.count)} <span class="muted">({formatPercent(item.count, total)})</span>
          </span>
        </div>
      ))}
    </div>
  );
}

function Histogram({ bins }: { bins: Bin[] }) {
  const max = Math.max(1, ...bins.map(b => b.count));
  if (bins.length === 0) return <p class="hint">No values.</p>;
  return (
    <div>
      <div class="histogram" role="img" aria-label={`Histogram with ${bins.length} bins`}>
        {bins.map((b, i) => (
          <div key={i} class="hbar" style={{ height: `${(b.count / max) * 100}%` }} title={`${b.label}: ${formatCount(b.count)}`} />
        ))}
      </div>
      <div class="histogram-axis">
        <span>{bins[0].label.split(' – ')[0]}</span>
        <span>{bins[bins.length - 1].label.split(' – ').pop()}</span>
      </div>
    </div>
  );
}

function Card({ label, value, sub }: { label: string; value: string; sub?: string }) {
  return (
    <div class="card">
      <div class="card-label">{label}</div>
      <div class="card-value" title={value}>
        {value}
      </div>
      {sub && <div class="card-sub">{sub}</div>}
    </div>
  );
}

function ProfileReport({ profile }: { profile: ColumnProfile }) {
  const n = profile.numeric;
  return (
    <>
      <div class="cards">
        <Card label="Type" value={TYPE_LABELS[profile.type]} sub={profile.type !== profile.detectedType ? `Detected: ${TYPE_LABELS[profile.detectedType]}` : 'Detected automatically'} />
        <Card label="Unique values" value={formatCount(profile.unique)} sub={formatPercent(profile.unique, profile.nonNull) + ' of non-empty'} />
        <Card label="Duplicate values" value={formatCount(profile.duplicates)} sub="Repeats of an earlier value" />
        <Card label="Empty / null" value={formatCount(profile.nulls)} sub={`${profile.nullPercent.toFixed(1)}% of ${formatCount(profile.rows)} rows`} />
        {profile.invalid > 0 && <Card label="Invalid" value={formatCount(profile.invalid)} sub={`Not a valid ${TYPE_LABELS[profile.type].toLowerCase()}`} />}
      </div>

      <div class="report">
        {n && (
          <section class="section">
            <h2>Statistics</h2>
            <dl class="kv">
              <dt>Sum</dt>
              <dd>{formatStat(n.sum)}</dd>
              <dt>Average</dt>
              <dd>{formatStat(n.mean)}</dd>
              <dt>Median</dt>
              <dd>{formatStat(n.median)}</dd>
              <dt>Minimum</dt>
              <dd>{formatStat(n.min)}</dd>
              <dt>Maximum</dt>
              <dd>{formatStat(n.max)}</dd>
              <dt>Std. deviation (sample)</dt>
              <dd>{formatStat(n.stdDev)}</dd>
              <dt>Variance</dt>
              <dd>{formatStat(n.variance)}</dd>
            </dl>
          </section>
        )}
        {n && (
          <section class="section">
            <h2>Percentiles</h2>
            <dl class="kv">
              {n.percentiles.map(p => (
                <Fragment key={p.p}>
                  <dt>P{p.p}</dt>
                  <dd>{formatStat(p.value)}</dd>
                </Fragment>
              ))}
            </dl>
          </section>
        )}
        {profile.dateRange && (
          <section class="section">
            <h2>Date range</h2>
            <dl class="kv">
              <dt>Earliest</dt>
              <dd>{profile.dateRange.min}</dd>
              <dt>Latest</dt>
              <dd>{profile.dateRange.max}</dd>
            </dl>
          </section>
        )}
        {profile.textLength && (
          <section class="section">
            <h2>Text length</h2>
            <dl class="kv">
              <dt>Shortest</dt>
              <dd>{profile.textLength.min} characters</dd>
              <dt>Longest</dt>
              <dd>{profile.textLength.max} characters</dd>
              <dt>Average</dt>
              <dd>{profile.textLength.mean.toFixed(1)} characters</dd>
            </dl>
          </section>
        )}
        <section class="section">
          <h2>Value distribution</h2>
          {profile.type === 'number' || profile.type === 'date' ? (
            <Histogram bins={profile.distribution} />
          ) : (
            <Bars items={profile.distribution} total={profile.nonNull} />
          )}
        </section>
        <section class="section">
          <h2>Most frequent values</h2>
          <Bars items={profile.topValues.map(t => ({ label: t.value, count: t.count }))} total={profile.nonNull} />
        </section>
      </div>
    </>
  );
}

function Overview() {
  const dataset = useSelector(store, s => s.dataset)!;
  const filtered = useSelector(store, s => s.filtered);
  const missing = useSelector(store, s => s.missingValues);
  const duplicates = useSelector(store, s => s.duplicateRows);
  const size = useMemo(() => estimateCsvSize(dataset), [dataset]);
  const count = (t: string) => dataset.columns.filter(c => c.type === t).length;
  const cells = dataset.rowCount * dataset.columns.length;
  return (
    <section class="section" style={{ marginBottom: 14 }}>
      <h2>Dataset overview</h2>
      <div class="cards" style={{ marginBottom: 0 }}>
        <Card label="Total rows" value={formatCount(dataset.rowCount)} />
        <Card label="Total columns" value={formatCount(dataset.columns.length)} />
        <Card label="Filtered rows" value={formatCount(filtered.length)} sub={formatPercent(filtered.length, dataset.rowCount) + ' of rows'} />
        <Card label="Duplicate rows" value={duplicates === null ? '…' : formatCount(duplicates)} />
        <Card label="Missing values" value={formatCount(missing)} sub={formatPercent(missing, cells) + ' of cells'} />
        <Card label="Numeric columns" value={String(count('number'))} />
        <Card label="Text columns" value={String(count('text'))} sub={`${count('date')} date · ${count('boolean')} boolean`} />
        <Card label="Estimated size" value={formatBytes(size)} sub="As CSV text" />
      </div>
    </section>
  );
}

export function ProfileView() {
  const dataset = useSelector(store, s => s.dataset);
  const filtered = useSelector(store, s => s.filtered);
  const { columnId, scope } = useSelector(local, s => s);
  const [query, setQuery] = useState('');

  const column = dataset?.columns.find(c => c.id === columnId) ?? dataset?.columns[0] ?? null;
  const isFiltered = scope === 'filtered' && filtered.length !== dataset?.rowCount;
  const profile = useMemo(
    () => (column ? profileColumn(column, scope === 'filtered' ? filtered : undefined) : null),
    [column, scope, scope === 'filtered' ? filtered : null],
  );
  if (!dataset) return null;

  const side = (
    <div class="panel-section">
      <h3>Columns</h3>
      <input class="input small" style={{ marginBottom: 6 }} placeholder="Find a column…" value={query} onInput={e => setQuery(e.currentTarget.value)} aria-label="Find a column" />
      <ul class="column-list" role="listbox" aria-label="Column to profile">
        {dataset.columns
          .filter(c => c.name.toLowerCase().includes(query.toLowerCase()))
          .map(c => (
            <li
              key={c.id}
              role="option"
              aria-selected={c.id === column?.id}
              class={cx(c.id === column?.id && 'active')}
              tabIndex={0}
              style={{ cursor: 'pointer' }}
              onClick={() => local.set({ columnId: c.id })}
              onKeyDown={e => (e.key === 'Enter' || e.key === ' ') && (e.preventDefault(), local.set({ columnId: c.id }))}
            >
              <span class={`badge ${c.type}`}>{TYPE_BADGES[c.type]}</span>
              <span class="name">{c.name}</span>
            </li>
          ))}
      </ul>
    </div>
  );

  return (
    <Workspace side={side} scroll>
      <Overview />
      {column && profile && (
        <>
          <div class="page-title">
            <h1>
              <Icon name="profile" /> {column.name}
            </h1>
            <div class="segmented" role="group" aria-label="Rows to profile">
              <button aria-pressed={scope === 'all'} onClick={() => local.set({ scope: 'all' })}>
                All {formatCount(dataset.rowCount)} rows
              </button>
              <button aria-pressed={scope === 'filtered'} onClick={() => local.set({ scope: 'filtered' })}>
                Filtered {formatCount(filtered.length)} rows
              </button>
            </div>
            {isFiltered && <span class="hint">Profiling the rows that match the Data Explorer filters.</span>}
          </div>
          <ProfileReport profile={profile} />
        </>
      )}
      {dataset.columns.length === 0 && <p class="muted">This dataset has no columns.</p>}
    </Workspace>
  );
}

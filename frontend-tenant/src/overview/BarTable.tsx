import { type BarRow, barWidth, formatCount } from './overview';

interface BarTableProps {
  caption: string;
  /** What the rows stand for. Read out only. */
  labelHeading: string;
  rows: BarRow[];
  /** The count of a full bar. */
  max: number;
}

/** A bar chart that is a table: every value can be read without the bars. */
export function BarTable({ caption, labelHeading, rows, max }: BarTableProps) {
  const hasShares = rows.some((row) => row.share !== undefined);
  return (
    <table className="w-full table-fixed text-sm">
      <caption className="pb-2 text-left text-base font-medium">{caption}</caption>
      <thead>
        <tr>
          <HiddenHeading className="w-26">{labelHeading}</HiddenHeading>
          <td className="p-0" />
          <HiddenHeading className="w-13">Personas</HiddenHeading>
          {hasShares && <HiddenHeading className="w-13">Share</HiddenHeading>}
        </tr>
      </thead>
      <tbody>
        {rows.map(({ label, count, share }, i) => (
          <tr key={i}>
            <th scope="row" className="py-1.5 pr-3 text-left font-normal wrap-anywhere">
              {label}
            </th>
            <td aria-hidden className="py-1.5">
              {count > 0 && (
                <div className="h-3 min-w-0.5 rounded-r-[4px] bg-chart" style={{ width: `${barWidth(count, max)}%` }} />
              )}
            </td>
            <td className="py-1.5 text-right tabular-nums">{formatCount(count)}</td>
            {share !== undefined && <td className="py-1.5 text-right text-text-muted tabular-nums">{share}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function HiddenHeading({ className, children }: { className: string; children: string }) {
  return (
    <th scope="col" className={`p-0 ${className}`}>
      <span className="sr-only">{children}</span>
    </th>
  );
}

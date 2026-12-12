import React from 'react';
import styles from './ChartContainer.css';

export function getChartAriaLabel(
  title: string,
  items: { label: string; value: number }[],
  formatValue = (value: number) => value.toLocaleString()
) {
  const values = items.map(
    (item) => `${item.label} ${formatValue(item.value)}`
  );

  return values.length ? `${title}: ${values.join(', ')}` : title;
}

interface ChartContainerProps {
  title: string;
  children: React.ReactNode;
}

function ChartContainer({ title, children }: ChartContainerProps) {
  return (
    <div className={styles.container}>
      <div className={styles.title}>{title}</div>

      <div className={styles.chart}>{children}</div>
    </div>
  );
}

export default ChartContainer;

/**
 * Built-in sample datasets. Generated from a seeded random generator so they are
 * the same every time (and can be scaled up for benchmarks) without shipping
 * large files.
 */

export interface SampleInfo {
  id: string;
  name: string;
  description: string;
  rows: number;
  create: () => string;
}

function mulberry32(seed: number) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const pick = <T,>(rand: () => number, items: readonly T[]): T => items[Math.floor(rand() * items.length)];

function csvField(value: string): string {
  return /[",\r\n]/.test(value) ? `"${value.replace(/"/g, '""')}"` : value;
}

function toCsv(header: string[], rows: string[][], delimiter = ','): string {
  const line = (r: string[]) => r.map(v => (delimiter === ',' ? csvField(v) : v)).join(delimiter);
  return [line(header), ...rows.map(line)].join('\n') + '\n';
}

const REGIONS = ['North', 'South', 'East', 'West', 'Central'];
const PRODUCTS: Record<string, [string, number][]> = {
  Electronics: [['Laptop', 1199], ['Monitor', 289], ['Headphones', 149], ['Keyboard', 79], ['Webcam', 69], ['Tablet', 499]],
  Furniture: [['Desk', 449], ['Office Chair', 329], ['Bookshelf', 159], ['Filing Cabinet', 219], ['Lamp', 49]],
  'Office Supplies': [['Paper (case)', 45], ['Pens (box)', 12], ['Stapler', 18], ['Notebooks (5-pack)', 22], ['Toner', 89]],
  Apparel: [['Polo Shirt', 35], ['Jacket', 120], ['Cap', 20], ['Hoodie', 55]],
};
const FIRST = ['Ava', 'Liam', 'Mia', 'Noah', 'Emma', 'Lucas', 'Sofia', 'Ethan', 'Isabella', 'Mateo', 'Chloe', 'Aiden', 'Zoe', 'Elijah', 'Layla', 'James', 'Nora', 'Leo', 'Aria', 'Daniel', 'Priya', 'Kenji', 'Fatima', 'Omar', 'Wei'];
const LAST = ['Garcia', 'Smith', 'Johnson', 'Nguyen', 'Brown', 'Patel', 'Kim', 'Lopez', 'Martin', 'Chen', 'Wilson', 'Moore', 'Taylor', 'Anderson', 'Thomas', 'Rossi', 'Müller', "O'Brien", 'Okafor', 'Silva'];
const COMPANIES = ['Acme Corp', 'Globex', 'Initech', 'Umbrella Ltd', 'Stark Supplies', 'Wayne & Sons', 'Hooli', 'Vandelay Industries', 'Soylent Co', 'Tyrell Systems', 'Cyberdyne', 'Wonka Foods'];
const NOTES = [
  '',
  '',
  '',
  '',
  'Rush order',
  'Gift wrap, please',
  'Customer asked for "express" delivery',
  'Deliver to loading dock, gate 3',
  'Split shipment:\nbox 1 today, box 2 next week',
  'Repeat customer',
];

/** Sales orders: numbers, dates, booleans, nulls, quoted and multi-line text. */
export function createSalesCsv(rowCount = 1000, seed = 42): string {
  const rand = mulberry32(seed);
  const departments = Object.keys(PRODUCTS);
  const start = Date.UTC(2024, 0, 1);
  const rows: string[][] = [];

  for (let i = 0; i < rowCount; i++) {
    const department = pick(rand, departments);
    const [product, basePrice] = pick(rand, PRODUCTS[department]);
    const quantity = 1 + Math.floor(rand() ** 2 * 20);
    const unitPrice = Math.round(basePrice * (0.9 + rand() * 0.2) * 100) / 100;
    const discount = pick(rand, [0, 0, 0, 0.05, 0.1, 0.15]);
    const amount = Math.round(quantity * unitPrice * (1 - discount) * 100) / 100;
    const date = new Date(start + Math.floor(rand() * 730) * 86_400_000);
    const rating = rand() < 0.15 ? '' : String(1 + Math.floor(rand() * 5));
    rows.push([
      `SO-${String(10001 + i)}`,
      date.toISOString().slice(0, 10),
      pick(rand, REGIONS),
      department,
      product,
      pick(rand, COMPANIES),
      String(quantity),
      unitPrice.toFixed(2),
      String(discount),
      amount.toFixed(2),
      rand() < 0.85 ? 'Yes' : 'No',
      rating,
      pick(rand, NOTES),
    ]);
  }

  return toCsv(
    ['OrderID', 'OrderDate', 'Region', 'Department', 'Product', 'Customer', 'Quantity', 'UnitPrice', 'Discount', 'Amount', 'Shipped', 'Rating', 'Notes'],
    rows,
  );
}

const TITLES: Record<string, string[]> = {
  Engineering: ['Software Engineer', 'Senior Engineer', 'Staff Engineer', 'Engineering Manager', 'QA Engineer'],
  Sales: ['Account Executive', 'Sales Manager', 'Sales Associate'],
  Marketing: ['Marketing Specialist', 'Content Writer', 'Marketing Manager'],
  Finance: ['Accountant', 'Financial Analyst', 'Controller'],
  'Human Resources': ['HR Generalist', 'Recruiter', 'HR Manager'],
  Support: ['Support Agent', 'Support Lead'],
};
const SALARY: Record<string, number> = {
  Engineering: 125000, Sales: 85000, Marketing: 80000, Finance: 95000, 'Human Resources': 75000, Support: 60000,
};

/** Employees: US-style dates, currency-formatted salaries, true/false values, empty managers. */
export function createEmployeesCsv(rowCount = 250, seed = 7): string {
  const rand = mulberry32(seed);
  const departments = Object.keys(TITLES);
  const rows: string[][] = [];
  for (let i = 0; i < rowCount; i++) {
    const department = pick(rand, departments);
    const first = pick(rand, FIRST);
    const last = pick(rand, LAST);
    const hired = new Date(Date.UTC(2012, 0, 1) + Math.floor(rand() * 4500) * 86_400_000);
    const salary = Math.round((SALARY[department] * (0.75 + rand() * 0.6)) / 500) * 500;
    rows.push([
      `E${String(1001 + i)}`,
      `${first} ${last}`,
      department,
      pick(rand, TITLES[department]),
      `${hired.getUTCMonth() + 1}/${hired.getUTCDate()}/${hired.getUTCFullYear()}`,
      `$${salary.toLocaleString('en-US')}`,
      rand() < 0.4 ? 'true' : 'false',
      (2.5 + rand() * 2.5).toFixed(1),
      i < 6 || rand() < 0.1 ? '' : `E${String(1001 + Math.floor(rand() * Math.min(i, 30)))}`,
      `${first}.${last}`.toLowerCase().replace(/[^a-z.]/g, '') + '@example.com',
    ]);
  }
  return toCsv(['EmployeeID', 'Name', 'Department', 'Title', 'HireDate', 'Salary', 'Remote', 'PerformanceRating', 'ManagerID', 'Email'], rows);
}

/** A small, deliberately messy semicolon-separated file to show the parser's recovery. */
export function createMessyCsv(): string {
  return [
    'id;city;temperature;recorded;ok;comment',
    '1;Lisbon;21,5;2024-06-01;yes;"Sunny; light breeze"',
    '2;Oslo;N/A;2024-06-01;no;',
    '3;"São Paulo";18;2024-06-02;yes;"He said ""great weather"""',
    '4;Nairobi;;2024-06-02;NULL;"Multi-line',
    'comment here"',
    '5;Tokyo;24;2024-06-03;yes;ok;extra field',
    '6;Denver;-3.5;2024-06-03',
    '7;  Lima  ;19;2024-06-04;no;  padded  ',
    '7;  Lima  ;19;2024-06-04;no;  padded  ',
    '',
    '8;Cairo;35;2024-06-05;yes;=HYPERLINK("http://example.com")',
  ].join('\r\n');
}

export const SAMPLES: SampleInfo[] = [
  {
    id: 'sales',
    name: 'Sales orders',
    description: '1,000 orders with dates, amounts, discounts, ratings and free-text notes.',
    rows: 1000,
    create: () => createSalesCsv(1000),
  },
  {
    id: 'employees',
    name: 'Employees',
    description: '250 employees with US-style dates, currency salaries and true/false flags.',
    rows: 250,
    create: () => createEmployeesCsv(250),
  },
  {
    id: 'messy',
    name: 'Messy weather log',
    description: 'Semicolons, quotes, multi-line text, nulls, duplicates and malformed rows.',
    rows: 9,
    create: createMessyCsv,
  },
];

# CSV guide for importing students

## Format
- Save as `*.csv`, UTF-8, no BOM.
- No header row; first line is data.
- Comma-separated. If a value contains a comma, wrap it in double quotes.
- Column order (10 columns): Name, Email, Password, Role, StudentCode, DateOfBirth, Phone, Gender, Address, MajorName.

## Value rules
- `Role`: only `Admin`, `Lecturer`, `Student` (case-insensitive); students must use `Student`.
- `Password`: minimum 6 characters; no special/uppercase required.
- `StudentCode`: recommended for students; leave blank for Admin/Lecturer if not needed.
- `DateOfBirth`: prefer ISO `yyyy-MM-dd` (e.g., `2005-02-04`).
- `Gender`: examples `Male`, `Female`, `Other` (optional; keep consistent).
- Optional fields (Phone/Address/Gender/StudentCode/DateOfBirth) can be empty; use consecutive commas.
- Duplicate emails are skipped when `skipDuplicates` is enabled (default in the service).
- `MajorName`: optional for Admin/Lecturer; for Students you can specify an existing major name (case-insensitive). Leave blank to use the default major. If the provided name is not found, the system falls back to the default major and logs a warning.

## Sample CSV (no header)
```
John Doe,john.doe@example.com,Password123,Student,SE001,2005-02-04,0972314822,Male,"137 Example St, District 1",Software Engineering
Jane Admin,jane.admin@example.com,Admin123,Admin,,1985-01-10,0901234567,Female,"123 Admin St, District 3",
Alex Lecturer,alex.lecturer@example.com,Lecturer123,Lecturer,,1990-05-15,0912345678,Male,"456 Lecturer Ave, District 5",
```

## Tips when exporting from Excel
- Keep the column order above; first row must be data.
- Save As -> CSV (Comma delimited), then verify encoding is UTF-8.

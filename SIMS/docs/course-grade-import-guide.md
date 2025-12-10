# Course Grade Import Guide

## Purpose
Lecturers can upload grades for an entire course using a CSV or Excel file. Admins and students are limited to viewing the uploaded grades.

## File requirements
- Accepted formats: `.csv`, `.xlsx`, `.xls`.
- Include a header row with exactly two columns: `StudentCode` and `Grade`.
- `StudentCode` must match the existing code of a student that is already enrolled in the target course.
- `Grade` accepts numeric values from `0` to `100` (decimals allowed, up to two places).
- Rows with missing or invalid data are skipped and reported back to the uploader.

## Sample CSV
```
StudentCode,Grade
GRD001,87.5
GRD002,92
GRD003,78.25
GRD004,84
GRD005,69.5
```

## Tips
- Export the roster from SIMS to confirm student codes before preparing the grade file.
- When saving from Excel, prefer UTF-8 CSV to avoid encoding issues.
- Uploading a new file overwrites existing grades for the matching student/course pairs, so you can rerun the import to fix mistakes.

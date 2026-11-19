# Frontend modules

Feature modules live in `src/features`; shared UI and utilities live in `src/shared`. The initial overview shell is in `App.tsx` until feature routing is introduced.

The `sql-scripts` feature fingerprints `.sql` files from inventoried repositories and tracks release/environment declarations through the local API. It does not execute SQL or send script bodies for storage.

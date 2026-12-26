Create these three UTF-8 text files locally. Do not commit them:

- postgres_password.txt — strong PostgreSQL password.
- admin_password.txt — initial administrator password (at least 8 characters; at most 72 UTF-8 bytes).
- jwt_secret.txt — random secret containing at least 32 UTF-8 bytes.

The files are mounted into the containers as Docker Compose secrets.

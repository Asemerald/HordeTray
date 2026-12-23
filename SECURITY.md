# Security

## Reporting a problem

Please use **Security > Report a vulnerability** on the GitHub page of this repository instead of a public issue.
Never include a real token, server address or `settings.json` in a report.

## What HordeTray protects

| Risk | Protection |
| --- | --- |
| Token read from disk | Encrypted with DPAPI for the current Windows user |
| Token sent to the wrong server | Encryption is bound to the server address; redirects are not followed |
| Token read on the network | Certificates are always validated; warning before saving a token for an `http://` server |
| Malicious server answer | Size limit, strict parsing, IDs escaped before being used in an address |
| Unwanted changes on Horde | Only `GET` requests exist in the code |

## What it cannot protect

- A program already running under your Windows account can decrypt the token, as with any DPAPI secret.
- On an `http://` server, anyone on the network path can read the token and the job data.

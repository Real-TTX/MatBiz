# Proposal: the capability `documents.archive` (version 1)

Status: proposal from MatBiz (package C-07), 2026-12-27. Nothing of it is built in MatPaper, MatPlatform or MatDesign. Until it is, a person enters address and key by hand on
`/Settings/Connections/MatPaper` in MatBiz, against MatPaper's own API (`/api/v1`).

## What it is for

An app that issues documents (MatBiz, later MatBill) files copies of them in MatPaper and fetches the documents that are marked for it there. A broker (MatOS) could connect
the two without anybody typing a key. The consumer works without the capability (`optional: true`).

```json
"consumes": [ { "capability": "documents.archive", "version": 1, "optional": true, "label": "Files invoices in", "params": { "tag": "MatBiz" } } ]
"provides": [ { "capability": "documents.archive", "version": 1, "label": "Keeps documents for" } ]
```

## A key capability

As in PLATFORM.md, "Capabilities": the values are the address of the provider and a key made for the consumer.

| Variable | Content | Secret |
|---|---|---|
| `MAT_DOCUMENTS_ARCHIVE_URL` | public address of MatPaper, for a link in the browser | no |
| `MAT_DOCUMENTS_ARCHIVE_INTERNAL_URL` | its address on the shared network, for the server of the consumer | no |
| `MAT_DOCUMENTS_ARCHIVE_KEY` | the key of the binding | yes |

**Parameters:** `tag`, the tag of the consumer (default: its name). It marks what the consumer files, and what a person marks for it.

**A binding** for the provider is a key with write access that belongs to a service person of its own, named after the consumer. No person signs in with it. Documents filed with it
are common, so everybody with the right to read common documents sees them; a personal inbox of the service person would be read by nobody. Removing the binding revokes the key and
leaves the documents and the service person.

## The calls it covers

Below `/api/provides/documents.archive/`, with the key as bearer token. Each does what the named call of `/api/v1` does today, limited to what the consumer needs.

| Call | Like today | For |
|---|---|---|
| `GET me` | `GET /api/v1/me` | whose key it is, `canWrite`; the check of address and key |
| `GET storage-locations` | `GET /api/v1/storage-locations` | the choice of a place |
| `POST documents` | `POST /api/v1/documents` | filing a file with `title`, `correspondent`, `type`, `tag`, `storageLocation`; answers `created`, `duplicate`, `blocked` or `nostorage` with the id |
| `GET documents?tag=&type=&page=` | `GET /api/v1/documents` | the confirmed documents with the tag of the consumer and the facts of an invoice |
| `GET documents/{id}/file` | the same | the file |
| `GET documents/{id}/xml` | the same | the original XML of an XRechnung |

It does not cover: other people's documents without the tag, changing or deleting documents, settings.

## What would have to be done

**MatPaper**

- Name the capability under `provides` in its `/api`, and answer `PUT`/`DELETE /api/bindings/documents.archive/{consumer}` with a key and its service person.
- The endpoints above on top of the services behind `/api/v1`.
- An upload with this key skips the inbox, or is confirmed at once. Today every upload waits in the inbox of the key's person until somebody confirms it.
- A missing document type is created for the binding. Today only an administrator may create one, and an upload with an unknown type gets 403.
- An idempotency key for uploads (the id of the consumer's job). Today a repeated upload is recognised by the hash of the file, which is not atomic when two arrive at once.

**MatPlatform:** nothing new. A key capability needs no code (`MatKeyBindingHandler`, `MatBindingAccess.Require("documents.archive")`).

**MatDesign:** a row in the table of PLATFORM.md and a section `documents.archive` (version 1) with the text above.

**MatBiz**

- `consumes` in its `/api`, and the variables before the values entered by hand; the page then shows them as fixed.
- The connection by hand belongs to a company, the variables belong to the installation. With several companies the binding has to name the one it is for; that is open.

# UserManagementAPI

UserManagementAPI is an ASP.NET Core Web API for TechHive Solutions internal HR and IT tools. It provides token-protected CRUD endpoints for managing user records.

## Authentication

Protected endpoints require a Bearer token:

```http
Authorization: Bearer techhive-secure-token
```

Requests with a missing or invalid token return:

```json
{ "error": "Unauthorized." }
```

## Endpoints

| Method | Route | Description |
| --- | --- | --- |
| GET | `/api/users` | Retrieve all users. |
| GET | `/api/users/{id}` | Retrieve a specific user by ID. |
| POST | `/api/users` | Add a new user. |
| PUT | `/api/users/{id}` | Update an existing user. |
| DELETE | `/api/users/{id}` | Remove a user by ID. |
| GET | `/api/test/error` | Trigger a test exception to validate error handling. |

## Middleware Pipeline

The middleware pipeline is configured in the required order:

1. `ErrorHandlingMiddleware` catches unhandled exceptions and returns a consistent JSON response.
2. `TokenAuthenticationMiddleware` validates Bearer tokens before protected endpoints run.
3. `RequestResponseLoggingMiddleware` logs the HTTP method, request path, and response status code.

The OpenAPI JSON endpoint remains public so documentation can be loaded during development.

## Run the API

```bash
dotnet run
```

When running in development, OpenAPI documentation is available at `/openapi/v1.json`.

## Debugging Fixes

The debugging pass identified and fixed these issues:

| Issue | Fix |
| --- | --- |
| Users could be created or updated with weak input checks. | Added stricter validation for required name, email, and department fields, length limits, and valid email parsing. |
| Duplicate emails could be added. | Normalized emails to lowercase and added conflict checks for POST and PUT. |
| Non-existent or invalid user IDs needed clearer behavior. | Added `404 Not Found` responses for missing users and `400 Bad Request` for IDs less than 1. |
| Unexpected endpoint failures could crash or leak details. | Added standardized error handling middleware that returns `{ "error": "Internal server error." }`. |
| Plain HTTP startup could fail in restricted Windows environments because HTTPS redirection warning logs attempted to use Windows Event Log. | Switched logging to console and made HTTPS redirection conditional on an HTTPS port configuration. |
| `GET /api/users` returned a deferred sorted enumerable. | Materialized the ordered users into an array so each response uses a stable snapshot. |
| Nullable request fields produced compiler warnings. | Updated request records and validation flow to handle nullable JSON input cleanly. |
| API endpoints were not protected. | Added token-based authentication middleware with `401 Unauthorized` JSON responses. |
| Audit logs were missing. | Added request/response logging middleware for method, path, and response status. |

## Test Notes

Manual edge-case requests are included in `UserManagementAPI.http`, including:

- Valid list, read, create, update, and delete requests with a valid Bearer token.
- Missing and invalid token requests that should return `401`.
- Missing user lookup with `/api/users/999`.
- Invalid ID lookup with `/api/users/0`.
- Invalid create request with empty fields and malformed email.
- Duplicate email create request.
- Update and delete requests for non-existent users.
- Error middleware validation with `/api/test/error`.


## Copilot Contribution Notes

Microsoft Copilot was used conceptually to guide the scaffolding, debugging, and middleware workflow for this exercise:

- Suggested likely bug categories: missing validation, failed lookup handling, unhandled exceptions, and inefficient response construction.
- Helped shape validation improvements for required fields, email format, length limits, duplicate email handling, and positive IDs.
- Helped design middleware for request/response logging, consistent JSON error handling, and Bearer-token authentication.
- Helped confirm the pipeline order required by the activity: error handling first, authentication next, logging last.
- Helped expand `UserManagementAPI.http` with valid-token, invalid-token, missing-token, validation, lookup, and exception test cases.

Answer to Question 1: Yes, Copilot was used conceptually to generate and refine the middleware approach, identify likely issues, and shape the test cases. The final implementation was reviewed and adjusted before saving.
# REST API Notes

This template attempts to maintain a RESTful convention to its endpoints.

The key outcomes of REST that I tried to follow in this template are:

* Avoiding verbs in endpoint paths (e.g. having `/foo/bar/actions` rather than `/foo/bar/do-action`). The only verbs in
  play should be HTTP actions (e.g. `GET`, `POST`, `PATCH`, etc).
* Properties of an object should be nested under the object. For example, one could have `/foo/1` and
  `/foo/1/advanced-property`

That being said, REST is a convention. It is not a hard requirement. If you feel like you're tying yourself up in knots
over finding a RESTful phrasing, then perhaps that is a good reason to deviate from the convention.

## Error Responses

Services refuse a request by throwing one of the exceptions in `Common.Exceptions` (`Responses/`). The API's
`ApiExceptionHandler` turns each into a ProblemDetails response, with the exception's message as the detail:

| Exception                     | Status                  |
| ----------------------------- | ----------------------- |
| `NoChangesToModifyException`  | 304 Not Modified        |
| `BadRequestException`         | 400 Bad Request         |
| `ForbiddenException`          | 403 Forbidden           |
| `ResourceNotFoundException`   | 404 Not Found           |
| `ConflictException`           | 409 Conflict            |
| `RequestTooLargeException`    | 413 Payload Too Large   |
| `LockedException`             | 423 Locked              |
| `ServiceUnavailableException` | 503 Service Unavailable |

`ResourceNotFoundException` takes an optional message. Without one, the response has no detail.

`BadRequestException`, `ConflictException` and `ServiceUnavailableException` implement `ICodedException` and take an
optional machine-readable code. When it is set, the response carries it as the extension member `code`, so a client can
tell refusals with the same status apart without reading the detail:

```json
{
  "status": 409,
  "title": "Conflict",
  "detail": "A customer with that name already exists.",
  "code": "name-taken"
}
```

Use `ForbiddenException` for a refusal that depends on the resource itself, which authorization policies cannot see.
Failures of upstream dependencies are not thrown with these types. The connectors' own exceptions map to 502 Bad Gateway
with a fixed detail, so internal host names and upstream messages stay in the server log.

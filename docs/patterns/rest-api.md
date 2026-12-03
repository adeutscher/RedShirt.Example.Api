# REST API Notes

This template attempts to maintain a RESTful convention to its endpoints.

The key outcomes of REST that I tried to follow in this template are:

* Avoiding verbs in endpoint paths (e.g. having `/foo/bar/actions` rather than `/foo/bar/do-action`). The only verbs in
  play should be HTTP actions (e.g. `GET`, `POST`, `PATCH`, etc).
* Properties of an object should be nested under the object. For example, one could have `/foo/1` and
  `/foo/1/advanced-property`

That being said, REST is a convention. It is not a hard requirement. If you feel like you're tying yourself up in knots
over finding a RESTful phrasing, then perhaps that is a good reason to deviate from the convention.
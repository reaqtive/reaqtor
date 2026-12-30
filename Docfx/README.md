# API reference

This folder has the source of the API reference at <https://reaqtive.net/documentation/api/>. [docfx](https://dotnet.github.io/docfx/) generates it from the XML documentation comments in the projects under `Nuqleon/Core`, `Reaqtive/Core`, and `Reaqtor/Core`.

To build the pages, run these commands in the root of the repository:

```
dotnet tool restore
dotnet docfx Docfx/docfx.json
```

This takes about 10 minutes. The output goes to `.docs/documentation/api`. To look at it in a browser:

```
dotnet docfx serve .docs/documentation/api --open-browser
```

Use a normal clone. In a git worktree, docfx leaves out the links to the source code.

New libraries are included automatically, if the name of the project starts with the name of its layer, such as `Nuqleon.`.

The look is the `modern` template of docfx, with the colors and logo in `templates/reaqtive/public`.

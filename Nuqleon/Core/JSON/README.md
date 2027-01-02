# Nuqleon JSON

This folder contains libraries to work with JSON, which are also used for Bonsai expression tree serialization and DataModel serialization.

## `Nuqleon.Json`

Provides a simple object model for JSON, a parser, a printer, and visitors. [Learn more](Nuqleon.Json)

## `Nuqleon.Json.Interop.Newtonsoft`

Provides interoperability with `Newtonsoft.Json` using `JsonReader` and `JsonWriter` implementations. [Learn more](Nuqleon.Json.Interop.Newtonsoft)

## `Nuqleon.Json.Interop.SystemTextJson`

Provides interoperability with `System.Text.Json` using `Utf8JsonReader` and `Utf8JsonWriter`. [Learn more](Nuqleon.Json.Interop.SystemTextJson)

## `Nuqleon.Json.Serialization`

Provides fast JSON serialization for objects using runtime code compilation for specialized parsers and printers. [Learn more](Nuqleon.Json.Serialization)

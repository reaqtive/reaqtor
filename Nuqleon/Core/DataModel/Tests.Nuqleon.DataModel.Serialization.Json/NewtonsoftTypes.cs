// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace Newtonsoft.Json.Linq;

// NB: These stand in for the types with the same names in Newtonsoft.Json, which the serializer recognizes by namespace.
//     This way, the tests do not need a reference to that library.

internal sealed class JObject : Dictionary<string, object>;

internal sealed class JArray : List<object>;

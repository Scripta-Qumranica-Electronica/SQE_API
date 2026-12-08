using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SQE.API.Server.Helpers;

/// <summary>
///  Makes the schema of a class describe what its JSON really looks like, where Swashbuckle
///  misses it:
///  - An enum property with its own [JsonConverter(typeof(JsonStringEnumConverter))] is written
///  as the name of the value, not as a number (Swashbuckle only sees such a converter on the
///  enum type itself).
///  - A property referring to the schema of another class or of an enum can be null when it is
///  not required and its type allows null (OpenAPI 3.0 ignores nullable next to a $ref, so it
///  goes into an allOf).
/// </summary>
public class SerializedJsonSchemaFilter : ISchemaFilter
{
	public void Apply(OpenApiSchema schema, SchemaFilterContext context)
	{
		foreach (var property in context.Type.GetProperties(
						 BindingFlags.Public | BindingFlags.Instance))
		{
			var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);

			if (!schema.Properties.TryGetValue(name, out var propertySchema))
				continue;

			// Only plain enum properties carry their own converter (Enum.GetNames throws for any
			// other type, which shows up as soon as the spec is generated)
			if (property.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType
				== typeof(JsonStringEnumConverter))
			{
				schema.Properties[name] = new OpenApiSchema
				{
						Type = "string"
						, Enum = Enum.GetNames(property.PropertyType)
									 .Select(x => (IOpenApiAny)new OpenApiString(x))
									 .ToList()
						,
				};
			}
			else if ((propertySchema.Reference != null)
					 && (!property.PropertyType.IsValueType
						 || (Nullable.GetUnderlyingType(property.PropertyType) != null))
					 && !schema.Required.Contains(name))
			{
				schema.Properties[name] = new OpenApiSchema
				{
						AllOf = { propertySchema }
						, Nullable = true
						,
				};
			}
		}
	}
}

/// <summary>
///  Marks every request body as required: an [ApiController] rejects a request without a body
///  for a [FromBody] parameter.
/// </summary>
public class RequiredRequestBodyFilter : IRequestBodyFilter
{
	public void Apply(OpenApiRequestBody requestBody, RequestBodyFilterContext context)
		=> requestBody.Required = true;
}

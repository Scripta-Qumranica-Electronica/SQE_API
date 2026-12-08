using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace SQE.ApiTest;

/// <summary>
///  This a suite of integration tests for the OpenAPI (swagger) description of the API.
/// </summary>
public partial class WebControllerTest
{
	/// <summary>
	///  The swagger description must describe the JSON as the API really writes it, since clients
	///  validate responses against it.
	/// </summary>
	[Fact]
	[Trait("Category", "Utilities")]
	public async Task SwaggerDescribesTheJsonAsWritten()
	{
		var response = await _client.GetAsync("/swagger/v1/swagger.json");
		response.EnsureSuccessStatusCode();

		using var spec = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		var schemas = spec.RootElement.GetProperty("components").GetProperty("schemas");

		JsonElement Property(string schema, string property)
			=> schemas.GetProperty(schema).GetProperty("properties").GetProperty(property);

		// Every request body is required
		var requestBodies = spec.RootElement.GetProperty("paths")
								.EnumerateObject()
								.SelectMany(path => path.Value.EnumerateObject())
								.Where(operation => operation.Value.TryGetProperty(
											   "requestBody"
											   , out _))
								.Select(operation => operation.Value.GetProperty("requestBody"))
								.ToList();

		Assert.NotEmpty(requestBodies);

		Assert.All(
				requestBodies
				, x => Assert.True(x.GetProperty("required").GetBoolean()));

		// An enum property with its own string converter is written as a string
		foreach (var (schema, property, value) in new[]
				 {
						 ("ImageDTO", "lightingType", "direct")
						 , ("ImageDTO", "lightingDirection", "left")
						 , ("ImageDTO", "side", "recto")
						 , ("ArtefactDTO", "side", "recto")
						 ,
				 })
		{
			var enumProperty = Property(schema, property);
			Assert.Equal("string", enumProperty.GetProperty("type").GetString());

			Assert.Contains(
					value
					, enumProperty.GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
		}

		// An enum property without one is written as a number
		Assert.True(Property("ImagedObjectTextFragmentMatchDTO", "side").TryGetProperty("$ref", out _));
		Assert.Equal("integer", schemas.GetProperty("SideDesignation").GetProperty("type").GetString());

		// An optional reference to another schema may be null, a required one may not
		foreach (var (schema, property) in new[]
				 {
						 ("SignInterpretationDTO", "commentary")
						 , ("InterpretationAttributeDTO", "commentary")
						 , ("PlacementDTO", "translate")
						 , ("ImageDTO", "placement")
						 , ("ImagedObjectDTO", "recto")
						 , ("ImagedObjectDTO", "verso")
						 ,
				 })
		{
			var nullableProperty = Property(schema, property);
			Assert.True(nullableProperty.GetProperty("nullable").GetBoolean());
			Assert.Single(nullableProperty.GetProperty("allOf").EnumerateArray());
		}

		Assert.True(Property("ScriptArtefactCharactersDTO", "placement").TryGetProperty("$ref", out _));

		// An artefact without an image has no imaged object
		Assert.True(Property("ArtefactDTO", "imagedObjectId").GetProperty("nullable").GetBoolean());

		// The email address of an editor is hidden as an empty string
		Assert.False(Property("EditorDTO", "email").TryGetProperty("minLength", out _));
	}
}

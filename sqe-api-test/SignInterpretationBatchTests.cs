using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using DeepEqual.Syntax;
using SQE.API.DTO;
using SQE.ApiTest.ApiRequests;
using SQE.ApiTest.Helpers;
using Xunit;

namespace SQE.ApiTest;

/// <summary>
///  Integration tests for creating sign interpretations exactly as submitted (singly and in
///  batches) and for how their variant rank reads back.
/// </summary>
public partial class WebControllerTest
{
	private async Task<SignInterpretationDTO> _getSignInterpretationAsync(
			uint   editionId
			, uint signInterpretationId)
	{
		var request = new Get.V1_Editions_EditionId_SignInterpretations_SignInterpretationId(
				editionId
				, signInterpretationId);

		await request.SendAsync(_client, auth: true);
		request.HttpResponseMessage.EnsureSuccessStatusCode();

		return request.HttpResponseObject;
	}

	private async Task<SignInterpretationCreatedDTO> _postSignInterpretationAsync(
			uint                          editionId
			, SignInterpretationCreateDTO payload)
	{
		var request = new Post.V1_Editions_EditionId_SignInterpretations(editionId, payload);

		await request.SendAsync(_client, auth: true);
		request.HttpResponseMessage.EnsureSuccessStatusCode();

		return request.HttpResponseObject;
	}

	private static SetInterpretationRoiDTO _testRoi(uint artefactId) => new()
	{
			artefactId = artefactId
			, exceptional = false
			, shape = "POLYGON((0 0,103 0,103 151,0 151,0 0))"
			, stanceRotation = 0
			, translate = new TranslateDTO
			{
					x = 3581
					, y = 1956
					,
			}
			, valuesSet = false
			,
	};

	private static InterpretationAttributeCreateDTO _attribute(
			uint     attributeId
			, uint   attributeValueId
			, string commentary = null) => new()
	{
			attributeId = attributeId
			, attributeValueId = attributeValueId
			, commentary = commentary
			,
	};

	/// <summary>
	///  A sign created with an ROI keeps it, and every attribute keeps its own commentary
	///  (the sign commentary is not copied onto the attributes).
	/// </summary>
	[Fact]
	[Trait("Category", "Sign Interpretation")]
	public async Task CanCreateSignInterpretationWithRoiAndOwnCommentaries()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();
		var (_, line, previous, next, _) = await _getTestingSignInterpretationData(editionId);

		var artefactId = (await ArtefactHelpers.GetEditionArtefacts(editionId, _client))
						 .artefacts.First()
						 .id;

		var created = await _postSignInterpretationAsync(
				editionId
				, new SignInterpretationCreateDTO
				{
						character = "ט"
						, isVariant = false
						, lineId = line.lineId
						, previousSignInterpretationIds = new[] { previous }
						, nextSignInterpretationIds = new[] { next }
						, breakPreviousAndNextSignInterpretations = true
						, attributes = new[]
						{
								_attribute(1, 1, "a letter")
								, _attribute(6, 20)
								,
						}
						, rois = new[] { _testRoi(artefactId) }
						, commentary = new CommentaryCreateDTO { commentary = "the sign" }
						,
				});

		var sign = Assert.Single(created.created);

		// The ROI was stored with the sign
		var roi = Assert.Single(sign.rois);
		Assert.Equal(artefactId, roi.artefactId);
		Assert.Equal(sign.signInterpretationId, roi.signInterpretationId);
		Assert.Equal(new[] { next }, sign.nextSignInterpretations.Select(x => x.nextSignInterpretationId));

		// Each attribute has its own commentary, or none
		var stored = await _getSignInterpretationAsync(editionId, sign.signInterpretationId);
		Assert.Equal("the sign", stored.commentary.commentary);
		Assert.Equal("a letter", stored.attributes.Single(x => x.attributeValueId == 1).commentary.commentary);
		Assert.Null(stored.attributes.Single(x => x.attributeValueId == 20).commentary);
		Assert.Single(stored.rois);
		Assert.False(stored.isVariant);
	}

	/// <summary>
	///  The variant rank of each interpretation of a sign reads back as written: a variant
	///  ranks below the other readings, a further main reading ties with the best one, and an
	///  interpretation without siblings is no variant.
	/// </summary>
	[Fact]
	[Trait("Category", "Sign Interpretation")]
	public async Task SignInterpretationsReadBackTheirVariantRank()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();

		var (_, line, previous, next, afterNext) =
				await _getTestingSignInterpretationData(editionId);

		// A new main reading of the existing sign between previous and afterNext ties with the
		// imported (unranked) reading, so neither becomes a variant
		var joined = Assert.Single(
				(await _postSignInterpretationAsync(
						editionId
						, new SignInterpretationCreateDTO
						{
								character = "ט"
								, isVariant = false
								, lineId = line.lineId
								, previousSignInterpretationIds = new[] { previous }
								, nextSignInterpretationIds = new[] { afterNext }
								, attributes = new[] { _attribute(1, 1) }
								, rois = new SetInterpretationRoiDTO[0]
								,
						})).created);

		var imported = await _getSignInterpretationAsync(editionId, next);
		Assert.Equal(imported.signId, joined.signId);
		Assert.False(joined.isVariant);
		Assert.False(imported.isVariant);

		// A new sign submitted as a variant has nothing that ranks above it
		var lone = Assert.Single(
				(await _postSignInterpretationAsync(
						editionId
						, new SignInterpretationCreateDTO
						{
								character = "ס"
								, isVariant = true
								, lineId = line.lineId
								, previousSignInterpretationIds = new[] { previous }
								, nextSignInterpretationIds = new[] { joined.signInterpretationId }
								, breakPreviousAndNextSignInterpretations = true
								, attributes = new[] { _attribute(1, 1) }
								, rois = new SetInterpretationRoiDTO[0]
								,
						})).created);

		Assert.False(lone.isVariant);

		// A variant of it ranks below it
		var variantRequest = new Post.V1_Editions_EditionId_SignInterpretations_SignInterpretationId(
				editionId
				, lone.signInterpretationId
				, new SignInterpretationVariantDTO
				{
						character = "ש"
						, attributeId = 1
						, attributeValueId = 1
						,
				});

		await variantRequest.SendAsync(_client, auth: true);
		variantRequest.HttpResponseMessage.EnsureSuccessStatusCode();

		var variant = variantRequest.HttpResponseObject.created.Single();
		Assert.Equal(lone.signId, variant.signId);
		Assert.True(variant.isVariant);
		Assert.False((await _getSignInterpretationAsync(editionId, lone.signInterpretationId)).isVariant);

		// The same ranks come back through the text
		var text = await EditionHelpers.GetEditionTextFragmentWithSigns(
				editionId
				, _client
				, Request.DefaultUsers.User1);

		var interpretations = text.textFragments.SelectMany(x => x.lines)
								  .SelectMany(x => x.signs)
								  .SelectMany(x => x.signInterpretations)
								  .ToDictionary(x => x.signInterpretationId);

		Assert.True(interpretations[variant.signInterpretationId].isVariant);
		Assert.False(interpretations[lone.signInterpretationId].isVariant);
		Assert.False(interpretations[joined.signInterpretationId].isVariant);
		Assert.False(interpretations[next].isVariant);
	}

	/// <summary>
	///  A batch stores a run of signs exactly as given, in order and linked one to the next,
	///  between the anchors.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	[Trait("Category", "Sign Interpretation")]
	public async Task CanCreateSignInterpretationsBatch(bool realtime)
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();

		var (textFragment, line, previous, next, _) =
				await _getTestingSignInterpretationData(editionId);

		var artefactId = (await ArtefactHelpers.GetEditionArtefacts(editionId, _client))
						 .artefacts.First()
						 .id;

		// The anchor after is found from the anchor before
		var batch = new SignInterpretationBatchCreateDTO
		{
				lineId = line.lineId
				, previousSignInterpretationIds = new[] { previous }
				, breakPreviousAndNextSignInterpretations = true
				, signs = new[]
				{
						new SignInterpretationBatchSignDTO
						{
								interpretations = new[]
								{
										new SignInterpretationBatchInterpretationDTO
										{
												character = "ש"
												, attributes = new[] { _attribute(1, 1, "clear") }
												, rois = new[] { _testRoi(artefactId) }
												, commentary = new CommentaryCreateDTO { commentary = "first" }
												,
										}
										,
								}
								,
						}
						, new SignInterpretationBatchSignDTO
						{
								interpretations = new[]
								{
										// A space has no character, as in the imported text
										new SignInterpretationBatchInterpretationDTO
										{
												character = ""
												, attributes = new[] { _attribute(1, 2) }
												, rois = new SetInterpretationRoiDTO[0]
												,
										}
										,
								}
								,
						}
						, new SignInterpretationBatchSignDTO
						{
								interpretations = new[]
								{
										new SignInterpretationBatchInterpretationDTO
										{
												character = "ל"
												, attributes = new[] { _attribute(1, 1) }
												, rois = new SetInterpretationRoiDTO[0]
												,
										}
										, new SignInterpretationBatchInterpretationDTO
										{
												character = "ד"
												, attributes = new[] { _attribute(1, 1) }
												, rois = new SetInterpretationRoiDTO[0]
												,
										}
										,
								}
								,
						}
						,
				}
				,
		};

		var request = new Post.V1_Editions_EditionId_SignInterpretations_Batch(editionId, batch);

		await request.SendAsync(
				new List<ListenerMethods>
				{
						request.AvailableListeners.CreatedSignInterpretation
						, request.AvailableListeners.UpdatedSignInterpretations
						,
				}
				, realtime
						? null
						: _client
				, StartConnectionAsync
				, true
				, listenToEdition: true
				, requestRealtime: realtime);

		if (!realtime)
			request.HttpResponseMessage.EnsureSuccessStatusCode();

		var response = realtime
				? request.SignalrResponseObject
				: request.HttpResponseObject;

		// The other clients receive the same
		response.created.ShouldDeepEqual(request.CreatedSignInterpretation.signInterpretations);
		response.updated.ShouldDeepEqual(request.UpdatedSignInterpretations.signInterpretations);

		// The interpretations come back in the order submitted, exactly as submitted
		var created = response.created;
		Assert.Equal(new[] { "ש", "", "ל", "ד" }, created.Select(x => x.character));
		Assert.Equal(new[] { false, false, false, true }, created.Select(x => x.isVariant));
		Assert.Equal(created[2].signId, created[3].signId);
		Assert.Equal(3, created.Select(x => x.signId).Distinct().Count());

		Assert.Equal(new uint[] { 1 }, created[0].attributes.Select(x => x.attributeValueId));
		Assert.Equal(new uint[] { 2 }, created[1].attributes.Select(x => x.attributeValueId));
		Assert.Equal("first", created[0].commentary.commentary);
		Assert.Equal("clear", created[0].attributes.Single().commentary.commentary);
		Assert.Equal(artefactId, Assert.Single(created[0].rois).artefactId);
		Assert.All(created.Skip(1), x => Assert.Empty(x.rois));

		// Only the anchor before is reported as updated, and the link it had onward is broken
		var updated = Assert.Single(response.updated);
		Assert.Equal(previous, updated.signInterpretationId);

		Assert.Equal(
				new[] { created[0].signInterpretationId }
				, updated.nextSignInterpretations.Select(x => x.nextSignInterpretationId));

		// The run is linked one sign to the next, and its last sign to the anchor after
		uint[] NextIds(SignInterpretationDTO x)
			=> x.nextSignInterpretations.Select(y => y.nextSignInterpretationId).OrderBy(y => y).ToArray();

		Assert.Equal(new[] { created[1].signInterpretationId }, NextIds(created[0]));

		Assert.Equal(
				new[] { created[2].signInterpretationId, created[3].signInterpretationId }
						.OrderBy(x => x)
				, NextIds(created[1]));

		Assert.Equal(new[] { next }, NextIds(created[2]));
		Assert.Equal(new[] { next }, NextIds(created[3]));

		// And the text reads the run in the line
		var text = await EditionHelpers.GetEditionTextFragmentWithSigns(
				editionId
				, _client
				, Request.DefaultUsers.User1);

		var signs = text.textFragments.First(x => x.textFragmentId == textFragment.textFragmentId)
						.lines.First(x => x.lineId == line.lineId)
						.signs;

		Assert.Equal(new[] { "ש" }, signs[1].signInterpretations.Select(x => x.character));
		Assert.Equal(new[] { "" }, signs[2].signInterpretations.Select(x => x.character));

		Assert.Equal(
				new[] { ("ד", true), ("ל", false) }
				, signs[3].signInterpretations.Select(x => (x.character, x.isVariant)).OrderBy(x => x.character));
	}

	/// <summary>
	///  Without breaking the anchors a batch adds a parallel path: the anchors stay linked, and
	///  the run has no shortcut from an inner sign to the anchor after.
	/// </summary>
	[Fact]
	[Trait("Category", "Sign Interpretation")]
	public async Task CanCreateSignInterpretationsBatchAsParallelPath()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();
		var (_, line, previous, next, _) = await _getTestingSignInterpretationData(editionId);

		SignInterpretationBatchSignDTO Letter(string character) => new()
		{
				interpretations = new[]
				{
						new SignInterpretationBatchInterpretationDTO
						{
								character = character
								, attributes = new[] { _attribute(1, 1) }
								, rois = new SetInterpretationRoiDTO[0]
								,
						}
						,
				}
				,
		};

		// The anchor before is found from the anchor after
		var request = new Post.V1_Editions_EditionId_SignInterpretations_Batch(
				editionId
				, new SignInterpretationBatchCreateDTO
				{
						lineId = line.lineId
						, nextSignInterpretationIds = new[] { next }
						, signs = new[] { Letter("א"), Letter("ב") }
						,
				});

		await request.SendAsync(_client, auth: true);
		request.HttpResponseMessage.EnsureSuccessStatusCode();

		var created = request.HttpResponseObject.created;

		Assert.Equal(
				new[] { created[1].signInterpretationId }
				, created[0].nextSignInterpretations.Select(x => x.nextSignInterpretationId));

		Assert.Equal(
				new[] { next }
				, created[1].nextSignInterpretations.Select(x => x.nextSignInterpretationId));

		var anchorBefore = await _getSignInterpretationAsync(editionId, previous);

		Assert.Equal(
				new[] { next, created[0].signInterpretationId }.OrderBy(x => x)
				, anchorBefore.nextSignInterpretations.Select(x => x.nextSignInterpretationId)
							  .OrderBy(x => x));
	}

	/// <summary>
	///  A batch must hold at least one sign, and every sign at least one interpretation.
	/// </summary>
	[Fact]
	[Trait("Category", "Sign Interpretation")]
	public async Task CannotCreateEmptySignInterpretationsBatch()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();
		var (_, line, previous, _, _) = await _getTestingSignInterpretationData(editionId);

		foreach (var signs in new[]
				 {
						 new SignInterpretationBatchSignDTO[0]
						 , new[]
						 {
								 new SignInterpretationBatchSignDTO
								 {
										 interpretations = new SignInterpretationBatchInterpretationDTO[0],
								 }
								 ,
						 }
						 ,
				 })
		{
			var request = new Post.V1_Editions_EditionId_SignInterpretations_Batch(
					editionId
					, new SignInterpretationBatchCreateDTO
					{
							lineId = line.lineId
							, previousSignInterpretationIds = new[] { previous }
							, signs = signs
							,
					});

			await request.SendAsync(_client, auth: true, shouldSucceed: false);
			Assert.Equal(HttpStatusCode.BadRequest, request.HttpResponseMessage.StatusCode);
		}
	}

	/// <summary>
	///  A batch that would close a loop in the sign stream is rejected over HTTP and SignalR,
	///  and nothing of it is stored.
	/// </summary>
	[Fact]
	[Trait("Category", "Sign Interpretation")]
	public async Task CannotCreateSignInterpretationsBatchThatClosesALoop()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();

		var (textFragment, line, previous, next, _) =
				await _getTestingSignInterpretationData(editionId);

		// The anchors are swapped: the sign before would follow the sign after
		var request = new Post.V1_Editions_EditionId_SignInterpretations_Batch(
				editionId
				, new SignInterpretationBatchCreateDTO
				{
						lineId = line.lineId
						, previousSignInterpretationIds = new[] { next }
						, nextSignInterpretationIds = new[] { previous }
						, signs = new[]
						{
								new SignInterpretationBatchSignDTO
								{
										interpretations = new[]
										{
												new SignInterpretationBatchInterpretationDTO
												{
														character = "א"
														, attributes = new[] { _attribute(1, 1) }
														, rois = new SetInterpretationRoiDTO[0]
														,
												}
												,
										}
										,
								}
								,
						}
						,
				});

		await request.SendAsync(
				_client
				, StartConnectionAsync
				, true
				, shouldSucceed: false
				, requestRealtime: true);

		Assert.False(request.HttpResponseMessage.IsSuccessStatusCode);
		Assert.Null(request.SignalrResponseObject);

		var text = await EditionHelpers.GetEditionTextFragmentWithSigns(
				editionId
				, _client
				, Request.DefaultUsers.User1);

		Assert.Equal(
				line.signs.Count
				, text.textFragments.First(x => x.textFragmentId == textFragment.textFragmentId)
					  .lines.First(x => x.lineId == line.lineId)
					  .signs.Count);
	}

	/// <summary>
	///  The lines of a text fragment carry their fragment and their editor.
	/// </summary>
	[Fact]
	[Trait("Category", "Text")]
	public async Task LinesOfTextFragmentCarryFragmentAndEditor()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();
		var (textFragment, _, _, _, _) = await _getTestingSignInterpretationData(editionId);

		var request = new Get.V1_Editions_EditionId_TextFragments_TextFragmentId_Lines(
				editionId
				, textFragment.textFragmentId);

		await request.SendAsync(_client, StartConnectionAsync, true);

		request.HttpResponseObject.ShouldDeepEqual(request.SignalrResponseObject);
		Assert.NotEmpty(request.HttpResponseObject.lines);

		Assert.All(
				request.HttpResponseObject.lines
				, x =>
				  {
					  Assert.Equal(textFragment.textFragmentId, x.textFragmentId);
					  Assert.NotEqual(0u, x.editorId);
				  });
	}
}

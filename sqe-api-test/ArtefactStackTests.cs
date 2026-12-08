using System.Linq;
using System.Threading.Tasks;
using Dapper;
using SQE.ApiTest.ApiRequests;
using SQE.ApiTest.Helpers;
using Xunit;

namespace SQE.ApiTest;

/// <summary>
///  Integration tests for artefacts in a stack (e.g. the recto and verso of one fragment).
/// </summary>
public partial class WebControllerTest
{
	/// <summary>
	///  Both artefacts of a stack can be deleted from an edition, whichever goes first. The
	///  stack row is shared with the edition the copy was made from, which must not be looked
	///  up when the second artefact is deleted.
	/// </summary>
	[Fact]
	[Trait("Category", "Artefact")]
	public async Task CanDeleteBothArtefactsOfAStack()
	{
		await using var editionCreator =
				new EditionHelpers.EditionCreator(_client, StartConnectionAsync);

		var editionId = await editionCreator.CreateEdition();

		(uint A, uint B) stack;

		await using (var conn = await _db.OpenNewConnectionAsync())
		{
			stack = await conn.QueryFirstAsync<(uint, uint)>(
					@"SELECT artefact_stack.artefact_A_id, artefact_stack.artefact_B_id
					  FROM artefact_stack
					  JOIN artefact_stack_owner USING(artefact_stack_id)
					  WHERE artefact_stack_owner.edition_id = @EditionId
					    AND NOT EXISTS (
					        SELECT 1
					        FROM roi_position
					        JOIN sign_interpretation_roi USING(roi_position_id)
					        JOIN sign_interpretation_roi_owner USING(sign_interpretation_roi_id)
					        WHERE roi_position.artefact_id IN (artefact_stack.artefact_A_id, artefact_stack.artefact_B_id)
					          AND sign_interpretation_roi_owner.edition_id = @EditionId)
					  LIMIT 1"
					, new { EditionId = editionId });
		}

		// The side B first: the side A is then looked up when its stack is already gone here
		foreach (var artefactId in new[] { stack.B, stack.A })
		{
			var delete = new Delete.V1_Editions_EditionId_Artefacts_ArtefactId(editionId, artefactId);
			await delete.SendAsync(_client, auth: true);
			delete.HttpResponseMessage.EnsureSuccessStatusCode();
		}

		var remaining = (await GetEditionArtefacts(editionId)).artefacts.Select(x => x.id).ToList();
		Assert.DoesNotContain(stack.A, remaining);
		Assert.DoesNotContain(stack.B, remaining);
	}
}

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SQE.API.DTO;

public class ImageStackDTO
{
	public uint? id { get; set; }

	[Required]
	public List<ImageDTO> images { get; set; }

	public int? masterIndex { get; set; }
}

public class ImagedObjectDTO
{
	[Required]
	public string id { get; set; }

	// Null for a side without images
	public ImageStackDTO recto { get; set; }

	public ImageStackDTO verso { get; set; }

	// Null unless the artefacts were requested
	public List<ArtefactDTO> artefacts { get; set; }
}

public class ImagedObjectListDTO
{
	[Required]
	public List<ImagedObjectDTO> imagedObjects { get; set; }
}

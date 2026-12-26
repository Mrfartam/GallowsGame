using System.ComponentModel.DataAnnotations;

namespace GallowsGame.DTOs;

public record CreateRoomDTO([Required] string Word);

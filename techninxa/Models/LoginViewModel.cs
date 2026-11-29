using System.ComponentModel.DataAnnotations;

namespace techninxa.Models;

public class LoginViewModel
{
	[Required(ErrorMessage = "Username is required")]
	[StringLength(150)]
	[Display(Name = "Username")]
	public string Username { get; set; } = string.Empty;

	[Required(ErrorMessage = "Password is required")]
	[DataType(DataType.Password)]
	[Display(Name = "Password")]
	public string Password { get; set; } = string.Empty;
}

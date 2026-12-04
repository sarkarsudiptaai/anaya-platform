namespace Anaya.Shared.Kernel;

public static class Errors
{
    public static Error NotFound(string what) => new("not_found", $"{what} was not found.");
    public static Error Validation(string message) => new("validation", message);
    public static Error Conflict(string message) => new("conflict", message);
    public static Error Unauthorized(string message) => new("unauthorized", message);
    public static Error Forbidden(string message) => new("forbidden", message);
}

namespace TestPlatform.Api.Services;

/// <summary>A request the API refuses, with the HTTP status to answer with.</summary>
public class ApiException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public static ApiException NotFound(string message) => new(StatusCodes.Status404NotFound, message);
    public static ApiException Conflict(string message) => new(StatusCodes.Status409Conflict, message);
    public static ApiException BadRequest(string message) => new(StatusCodes.Status400BadRequest, message);
}

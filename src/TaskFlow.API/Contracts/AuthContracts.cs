namespace TaskFlow.API.Contracts;

/// <summary>Anti-forgery request token the browser must echo in the <c>X-CSRF-TOKEN</c> header.</summary>
public sealed record CsrfTokenResponse(string CsrfToken);

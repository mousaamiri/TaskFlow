using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Abstractions;

public interface ITokenService
{
    AccessToken Generate(TokenSubject subject);
}

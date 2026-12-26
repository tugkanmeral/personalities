using MongoDB.Driver;

namespace Personalities.Api.Repositories;

public static class MongoErrors
{
    public static bool IsDuplicateKey(this MongoWriteException ex) =>
        ex.WriteError?.Category == ServerErrorCategory.DuplicateKey;
}

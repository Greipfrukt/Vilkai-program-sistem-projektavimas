global using Xunit;

[CollectionDefinition(Synq.TestKit.InfrastructureCollection.Name)]
public sealed class InfrastructureCollectionDefinition : ICollectionFixture<Synq.TestKit.InfrastructureFixture>;

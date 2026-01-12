using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Moq;
using System.Data.Common;
using System.Reflection;
using System.Security.Claims;

namespace EFCore.Interceptors.Core.Tests;

public class DbCommandInterceptorTests
{
    private readonly Mock<ILogger<Interceptors.DbCommandInterceptor>> _mockLogger;
    private readonly Mock<IServiceProvider> _mockServiceProvider;
    private readonly Interceptors.DbCommandInterceptor _interceptor;

    public DbCommandInterceptorTests()
    {
        _mockLogger = new Mock<ILogger<Interceptors.DbCommandInterceptor>>();
        _mockServiceProvider = new Mock<IServiceProvider>();
        
        _interceptor = new Interceptors.DbCommandInterceptor(_mockLogger.Object, _mockServiceProvider.Object);
    }

    [Fact]
    public void ApplyQueryTagging_WithHttpContext_AddsCorrelationAndUserIdComment()
    {
        // Arrange
        var command = CreateMockDbCommand();
        command.SetupProperty(c => c.CommandText);
        command.Object.CommandText = "SELECT * FROM Users WHERE Id = @id";
        
        // Mock the service provider to return a mock IHttpContextAccessor
        var mockHttpContextAccessor = new Mock<IHttpContextAccessor>();
        var mockHttpContext = new Mock<HttpContext>();
        var mockClaimsPrincipal = new Mock<ClaimsPrincipal>();
        var mockClaimsIdentity = new Mock<ClaimsIdentity>();
        
        mockClaimsIdentity.Setup(ci => ci.IsAuthenticated).Returns(true);
        mockClaimsIdentity.Setup(ci => ci.Name).Returns("TestUser");
        mockClaimsPrincipal.Setup(cp => cp.Identity).Returns(mockClaimsIdentity.Object);
        mockHttpContext.Setup(hc => hc.User).Returns(mockClaimsPrincipal.Object);
        mockHttpContext.Setup(hc => hc.TraceIdentifier).Returns("test-correlation-id");
        mockHttpContextAccessor.Setup(hca => hca.HttpContext).Returns(mockHttpContext.Object);
        
        _mockServiceProvider.Setup(sp => sp.GetService(typeof(IHttpContextAccessor)))
                           .Returns(mockHttpContextAccessor.Object);

        // Act
        ApplyQueryTaggingPrivate(command.Object);

        // Assert
        Assert.Contains("/* CorrelationId: test-correlation-id, UserId: TestUser */", command.Object.CommandText);
    }

    [Fact]
    public void ApplyQueryTransformation_SelectWithParameters_AddsOptionRecompileHint()
    {
        // Arrange
        var command = CreateMockDbCommand();
        command.SetupProperty(c => c.CommandText);
        command.Object.CommandText = "SELECT * FROM Users WHERE Id = @id AND Name = @name";

        // Act
        var transformedCommandText = ApplyQueryTransformationPrivate(command.Object);

        // Assert
        Assert.Contains("OPTION (RECOMPILE)", transformedCommandText);
    }

    [Fact]
    public void ApplyQueryTransformation_NonSelectStatement_DoesNotAddHint()
    {
        // Arrange
        var command = CreateMockDbCommand();
        command.SetupProperty(c => c.CommandText);
        command.Object.CommandText = "UPDATE Users SET Name = @name WHERE Id = @id";

        // Act
        var transformedCommandText = ApplyQueryTransformationPrivate(command.Object);

        // Assert
        Assert.DoesNotContain("OPTION (RECOMPILE)", transformedCommandText);
    }

    [Fact]
    public void ShouldAddRecompileHint_QueryWithParameters_ReturnsTrue()
    {
        // Arrange
        var commandText = "SELECT * FROM Users WHERE Id = @id";

        // Act
        var result = ShouldAddRecompileHintPrivate(commandText);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ShouldAddRecompileHint_QueryWithoutParameters_ReturnsFalse()
    {
        // Arrange
        var commandText = "SELECT * FROM Users WHERE Active = 1";

        // Act
        var result = ShouldAddRecompileHintPrivate(commandText);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void LogQueryPerformance_SlowQuery_LogsWarning()
    {
        // Arrange
        var command = CreateMockDbCommand();
        command.Setup(c => c.CommandText).Returns("SELECT * FROM Users");
        var duration = TimeSpan.FromMilliseconds(600); // More than 500ms threshold

        // Act
        LogQueryPerformancePrivate(command.Object, duration, "TestOperation");

        // Assert - Verify warning was logged
        _mockLogger.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString().Contains("Slow query detected")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception, string>>()),
            Times.Once);
    }

    [Fact]
    public void LogQueryPerformance_FastQuery_LogsDebug()
    {
        // Arrange
        var command = CreateMockDbCommand();
        command.Setup(c => c.CommandText).Returns("SELECT * FROM Users");
        var duration = TimeSpan.FromMilliseconds(100); // Less than 500ms threshold

        // Act
        LogQueryPerformancePrivate(command.Object, duration, "TestOperation");

        // Assert - Verify debug was logged (not warning)
        _mockLogger.Verify(
            x => x.Log(
                LogLevel.Debug,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString().Contains("Query executed")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception, string>>()!),
            Times.Once);
    }

    [Fact]
    public void GetCorrelationId_HttpContextAvailable_ReturnsTraceIdentifier()
    {
        // Arrange
        var mockHttpContextAccessor = new Mock<IHttpContextAccessor>();
        var mockHttpContext = new Mock<HttpContext>();
        mockHttpContext.Setup(hc => hc.TraceIdentifier).Returns("test-trace-id");
        mockHttpContextAccessor.Setup(hca => hca.HttpContext).Returns(mockHttpContext.Object);
        
        _mockServiceProvider.Setup(sp => sp.GetService(typeof(IHttpContextAccessor)))
                           .Returns(mockHttpContextAccessor.Object);

        // Act
        var correlationId = GetCorrelationIdPrivate();

        // Assert
        Assert.Equal("test-trace-id", correlationId);
    }

    [Fact]
    public void GetCorrelationId_HttpContextNotAvailable_ReturnsGuid()
    {
        // Arrange
        _mockServiceProvider.Setup(sp => sp.GetService(typeof(IHttpContextAccessor)))
                           .Returns(null!);

        // Act
        var correlationId = GetCorrelationIdPrivate();

        // Assert
        Assert.NotEmpty(correlationId);
        Assert.True(Guid.TryParse(correlationId, out _));
    }

    #region Private Helper Methods to Access Internal Methods

    private Mock<DbCommand> CreateMockDbCommand()
    {
        var mockCommand = new Mock<DbCommand>();
        mockCommand.Setup(c => c.CommandText).Returns("SELECT * FROM Users");
        return mockCommand;
    }

    private CommandCorrelatedEventData CreateCommandCorrelatedEventData(DbCommand command)
    {
        // Create CommandCorrelatedEventData using reflection to access internal constructor
        var eventType = typeof(CommandCorrelatedEventData);
        var dictionary = new Dictionary<string, object>() { { "correlationId", "test-correlation-id" } };
        var eventDefinition = Mock.Of<EventDefinitionBase>();
        var formatter = Mock.Of<Func<EventDefinitionBase, EventData, string>>();
        var connection = Mock.Of<DbConnection>();
        var dbCommand = command;
        var commandSource = CommandSource.LinqQuery;
        var startTime = DateTimeOffset.UtcNow;
        var correlationId = Guid.NewGuid();
        
        // Use reflection to create instance since constructor is internal
        var constructor = eventType.GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance,
            null,
            [
                typeof(EventDefinitionBase),
                typeof(Func<EventDefinitionBase, EventData, string>),
                typeof(DbConnection),
                typeof(DbCommand),
                typeof(CommandSource),
                typeof(Dictionary<string, object>),
                typeof(Guid)
            ],
            null
        );
        
        if (constructor != null)
        {
            var eventData = constructor.Invoke([
                eventDefinition, formatter, connection, dbCommand, commandSource, dictionary, correlationId
            ]);
            return (CommandCorrelatedEventData)eventData;
        }
        
        // Fallback: create mock if direct instantiation fails
        var mockEventData = new Mock<CommandCorrelatedEventData>(
            Mock.Of<EventDefinitionBase>(),
            Mock.Of<Func<EventDefinitionBase, EventData, string>>(),
            Mock.Of<DbConnection>(),
            command,
            CommandSource.LinqQuery,
            dictionary,
            Guid.NewGuid()
        );
        
        return mockEventData.Object;
    }

    private string ApplyQueryTransformationPrivate(DbCommand command)
    {
        // Using reflection to access private method for testing
        var method = typeof(Interceptors.DbCommandInterceptor).GetMethod("ApplyQueryTransformation", 
            BindingFlags.NonPublic | BindingFlags.Instance);
        
        method?.Invoke(_interceptor, [command]);
        
        return command.CommandText;
    }

    private bool ShouldAddRecompileHintPrivate(string commandText)
    {
        var method = typeof(Interceptors.DbCommandInterceptor).GetMethod("ShouldAddRecompileHint", 
            BindingFlags.NonPublic | BindingFlags.Instance);
        
        return (bool)method?.Invoke(_interceptor, [commandText])!;
    }

    private void LogQueryPerformancePrivate(DbCommand command, TimeSpan duration, string operationType)
    {
        var method = typeof(Interceptors.DbCommandInterceptor).GetMethod("LogQueryPerformance", 
            BindingFlags.NonPublic | BindingFlags.Instance);
        
        method?.Invoke(_interceptor, [command, duration, operationType]);
    }

    private string GetCorrelationIdPrivate()
    {
        var method = typeof(Interceptors.DbCommandInterceptor).GetMethod("GetCorrelationId", 
            BindingFlags.NonPublic | BindingFlags.Instance);
        
        return (string)method?.Invoke(_interceptor, null)!;
    }

    private void ApplyQueryTaggingPrivate(DbCommand command)
    {
        var method = typeof(Interceptors.DbCommandInterceptor).GetMethod("ApplyQueryTagging", 
            BindingFlags.NonPublic | BindingFlags.Instance);
        
        method?.Invoke(_interceptor, [command]);
    }

    #endregion
}
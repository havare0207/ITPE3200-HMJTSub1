using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using HMJT.Controllers;
using HMJT.DAL;
using HMJT.Models;
using HMJT.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HMJT.Tests.Controllers;

public class PresetQuestionRelationshipTests
{
    private const string OwnerId = "test-owner";

    private static readonly string[] Categories =
    {
        "Java",
        "JavaScript",
        "HTML/CSS",
        "Python",
        "Game History",
        "C#"
    };

    // Creates an isolated database for each repository test.
    private static GameDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<GameDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new GameDbContext(options);
    }

    // Creates a valid preset question.
    private static PresetQuestion CreatePresetQuestion(
        int id,
        string category)
    {
        return new PresetQuestion
        {
            PresetQuestionId = id,
            Category = category,
            QuestionText = $"Preset question {id}",
            Difficulty = Difficulty.Easy,
            AnswerA = "Correct answer",
            AnswerB = "Wrong answer B",
            AnswerC = "Wrong answer C",
            AnswerD = "Wrong answer D",
            CorrectAnswer = AnswerOption.A
        };
    }

    // Creates a valid user-created question.
    private static Question CreateCustomQuestion(
        int id,
        string category)
    {
        return new Question
        {
            QuestionId = id,
            GameId = 1,
            Category = category,
            QuestionText = $"Custom question {id}",
            Difficulty = Difficulty.Easy,
            AnswerA = "Correct answer",
            AnswerB = "Wrong answer B",
            AnswerC = "Wrong answer C",
            AnswerD = "Wrong answer D",
            CorrectAnswer = AnswerOption.A
        };
    }

    // Creates a custom game owned by the test user.
    private static Game CreateGame(int id)
    {
        return new Game
        {
            GameId = id,
            Name = $"Test Game {id}",
            OwnerUserId = OwnerId
        };
    }

    // Creates a substitute for ASP.NET Core Identity.
    private static UserManager<ApplicationUser> CreateUserManager(
        string? userId = OwnerId)
    {
        var store = Substitute.For<IUserStore<ApplicationUser>>();

        var manager = Substitute.For<UserManager<ApplicationUser>>(
            store,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null);

        manager.GetUserId(Arg.Any<ClaimsPrincipal>())
            .Returns(userId);

        return manager;
    }

    // Creates an MVC controller context for the test user.
    private static ControllerContext CreateControllerContext()
    {
        return new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(
                    new ClaimsIdentity(
                        new[]
                        {
                            new Claim(
                                ClaimTypes.NameIdentifier,
                                OwnerId)
                        },
                        "TestAuthentication"))
            }
        };
    }

    // Creates a GameController for preset-selection tests.
    private static GameController CreateGameController(
        IGameRepository repository,
        string? userId = OwnerId)
    {
        return new GameController(
            repository,
            CreateUserManager(userId),
            NullLogger<GameController>.Instance)
        {
            ControllerContext = CreateControllerContext()
        };
    }

    // Creates a GameplayController for custom-game tests.
    private static GameplayController CreateGameplayController(
        Game game,
        GameStateService state)
    {
        var repository = Substitute.For<IGameRepository>();

        repository.GetByIdForUser(game.GameId, OwnerId)
            .Returns(Task.FromResult<Game?>(game));

        repository.Update(Arg.Any<Game>())
            .Returns(Task.CompletedTask);

        var mechanics = new GameMechanicsService();
        var dice = new DiceService();

        var turnService = new GameTurnService(
            dice,
            mechanics,
            new QuestionService());

        return new GameplayController(
            turnService,
            state,
            mechanics,
            new BoardService(),
            dice,
            repository,
            CreateUserManager())
        {
            ControllerContext = CreateControllerContext()
        };
    }

    // Starts a custom game with two players on Easy difficulty.
    private static Task<IActionResult> StartCustomGame(
        GameplayController controller)
    {
        return controller.StartGame(
            "Alice",
            "Bob",
            "",
            "",
            "",
            "",
            Difficulty.Easy,
            GameMode.Custom,
            1);
    }

    // -------------------------------------------------
    // REPOSITORY TESTS
    // -------------------------------------------------

    // Positive: The same preset question can belong to multiple games.
    [Fact]
    public async Task SetPresetQuestion_SameQuestionCanBelongToTwoGames()
    {
        using var db = CreateDatabase();

        db.Games.AddRange(CreateGame(1), CreateGame(2));
        db.PresetQuestion.Add(CreatePresetQuestion(1, "Java"));

        await db.SaveChangesAsync();

        var repository = new GameRepository(db);

        await repository.SetPresetQuestion(1, new[] { 1 });
        await repository.SetPresetQuestion(2, new[] { 1 });

        db.ChangeTracker.Clear();

        var firstGame = await repository.GetByIdForUser(1, OwnerId);
        var secondGame = await repository.GetByIdForUser(2, OwnerId);

        Assert.NotNull(firstGame);
        Assert.NotNull(secondGame);

        Assert.Equal(
            1,
            Assert.Single(firstGame!.PresetQuestions).PresetQuestionId);

        Assert.Equal(
            1,
            Assert.Single(secondGame!.PresetQuestions).PresetQuestionId);

        Assert.Equal(1, await db.PresetQuestion.CountAsync());
    }

    // Positive: One game can contain multiple preset questions.
    [Fact]
    public async Task SetPresetQuestion_GameCanContainMultiplePresetQuestions()
    {
        using var db = CreateDatabase();

        db.Games.Add(CreateGame(1));

        db.PresetQuestion.AddRange(
            CreatePresetQuestion(1, "Java"),
            CreatePresetQuestion(2, "Python"));

        await db.SaveChangesAsync();

        var repository = new GameRepository(db);

        await repository.SetPresetQuestion(1, new[] { 1, 2 });

        db.ChangeTracker.Clear();

        var game = await repository.GetByIdForUser(1, OwnerId);

        Assert.NotNull(game);
        Assert.Equal(2, game!.PresetQuestions.Count);

        Assert.Contains(
            game.PresetQuestions,
            question => question.PresetQuestionId == 1);

        Assert.Contains(
            game.PresetQuestions,
            question => question.PresetQuestionId == 2);
    }

    // Positive: Removing a relationship does not delete the preset question
    // or remove its relationship with another game.
    [Fact]
    public async Task SetPresetQuestion_RemovingLinkPreservesOtherGames()
    {
        using var db = CreateDatabase();

        db.Games.AddRange(CreateGame(1), CreateGame(2));
        db.PresetQuestion.Add(CreatePresetQuestion(1, "Java"));

        await db.SaveChangesAsync();

        var repository = new GameRepository(db);

        await repository.SetPresetQuestion(1, new[] { 1 });
        await repository.SetPresetQuestion(2, new[] { 1 });

        await repository.SetPresetQuestion(1, Array.Empty<int>());

        db.ChangeTracker.Clear();

        var firstGame = await repository.GetByIdForUser(1, OwnerId);
        var secondGame = await repository.GetByIdForUser(2, OwnerId);

        Assert.NotNull(firstGame);
        Assert.NotNull(secondGame);

        Assert.Empty(firstGame!.PresetQuestions);
        Assert.Single(secondGame!.PresetQuestions);
        Assert.Equal(1, await db.PresetQuestion.CountAsync());
    }

    // Positive: Duplicate IDs do not create duplicate relationships.
    [Fact]
    public async Task SetPresetQuestion_DuplicateIdsCreateOnlyOneLink()
    {
        using var db = CreateDatabase();

        db.Games.Add(CreateGame(1));
        db.PresetQuestion.Add(CreatePresetQuestion(1, "Java"));

        await db.SaveChangesAsync();

        var repository = new GameRepository(db);

        await repository.SetPresetQuestion(1, new[] { 1, 1, 1 });

        db.ChangeTracker.Clear();

        var game = await repository.GetByIdForUser(1, OwnerId);

        Assert.NotNull(game);
        Assert.Single(game!.PresetQuestions);
    }

    // -------------------------------------------------
    // GAMEPLAY TESTS
    // -------------------------------------------------

    // Positive: A custom game can start using only linked preset questions.
    [Fact]
    public async Task StartGame_PresetQuestionsOnly_StartsSuccessfully()
    {
        var game = CreateGame(1);

        for (int i = 0; i < Categories.Length; i++)
        {
            game.PresetQuestions.Add(
                CreatePresetQuestion(i + 1, Categories[i]));
        }

        var state = new GameStateService();

        var controller = CreateGameplayController(game, state);

        var result = await StartCustomGame(controller);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.True(state.HasActiveGame);
        Assert.Equal(GameMode.Custom, state.GameMode);
        Assert.Equal(6, state.CustomQuestions.Count);
        Assert.All(
            state.CustomQuestions,
            question => Assert.True(question.QuestionId < 0));
    }

    // Positive: User-created and linked preset questions can be combined.
    [Fact]
    public async Task StartGame_CombinedQuestions_StartsSuccessfully()
    {
        var game = CreateGame(1);

        for (int i = 0; i < 3; i++)
        {
            game.Questions.Add(
                CreateCustomQuestion(i + 1, Categories[i]));
        }

        for (int i = 3; i < Categories.Length; i++)
        {
            game.PresetQuestions.Add(
                CreatePresetQuestion(i + 1, Categories[i]));
        }

        var state = new GameStateService();

        var controller = CreateGameplayController(game, state);

        await StartCustomGame(controller);

        Assert.True(state.HasActiveGame);
        Assert.Equal(6, state.CustomQuestions.Count);

        Assert.Equal(
            3,
            state.CustomQuestions.Count(q => q.QuestionId > 0));

        Assert.Equal(
            3,
            state.CustomQuestions.Count(q => q.QuestionId < 0));
    }

    // Positive: A linked preset question can be selected and answered.
    [Fact]
    public async Task Gameplay_LinkedPresetQuestion_CanBeAnswered()
    {
        var game = CreateGame(1);

        for (int i = 0; i < Categories.Length; i++)
        {
            game.PresetQuestions.Add(
                CreatePresetQuestion(i + 1, Categories[i]));
        }

        var state = new GameStateService();

        var controller = CreateGameplayController(game, state);

        await StartCustomGame(controller);

        controller.ConfirmStartGame();

        // Arrange a valid center-category selection.
        state.IsCenterChoicePending = true;

        var currentPlayer = state.GameSession!.Players[
            state.GameSession.CurrentPlayerIndex];

        currentPlayer.BoardSpaceId = 43;

        controller.SelectCenterCategory("Java");

        Assert.NotNull(state.CurrentTurn);

        Assert.Equal(
            -1,
            state.CurrentTurn!.Question.QuestionId);

        Assert.Equal(
            AnswerOption.A,
            state.CurrentTurn.Question.CorrectAnswer);

        controller.SubmitAnswer(AnswerOption.A);

        Assert.Contains("Java", currentPlayer.Wedges);
        Assert.Null(state.CurrentTurn);
    }

    // Negative: The combined question list must cover all six categories.
    [Fact]
    public async Task StartGame_MissingCategory_RejectsCustomGame()
    {
        var game = CreateGame(1);

        // Add only five of the six required categories.
        for (int i = 0; i < Categories.Length - 1; i++)
        {
            game.PresetQuestions.Add(
                CreatePresetQuestion(i + 1, Categories[i]));
        }

        var state = new GameStateService();

        var controller = CreateGameplayController(game, state);

        await StartCustomGame(controller);

        Assert.False(state.HasActiveGame);
        Assert.Contains("C#", state.Message);
        Assert.Empty(state.CustomQuestions);
        Assert.Equal(0, game.TimesPlayed);
    }

    // -------------------------------------------------
    // AUTHORIZATION AND VALIDATION TESTS
    // -------------------------------------------------

    // Negative: Unknown preset-question IDs must be rejected.
    [Fact]
    public async Task SelectPresetQuestions_InvalidId_ReturnsBadRequest()
    {
        var repository = Substitute.For<IGameRepository>();

        repository.GetByIdForUser(1, OwnerId)
            .Returns(Task.FromResult<Game?>(CreateGame(1)));

        repository.GetAllPresetQuestions()
            .Returns(Task.FromResult<IEnumerable<PresetQuestion>>(
                new[] { CreatePresetQuestion(1, "Java") }));

        var controller = CreateGameController(repository);

        var result = await controller.SelectPresetQuestions(
            1,
            new List<int> { 999 });

        Assert.IsType<BadRequestObjectResult>(result);

        await repository.DidNotReceive().SetPresetQuestion(
            Arg.Any<int>(),
            Arg.Any<IEnumerable<int>>());
    }

    // Negative: Users cannot change another user's game relationships.
    [Fact]
    public async Task SelectPresetQuestions_NotOwner_ReturnsNotFound()
    {
        var repository = Substitute.For<IGameRepository>();

        repository.GetByIdForUser(1, OwnerId)
            .Returns(Task.FromResult<Game?>(null));

        var controller = CreateGameController(repository);

        var result = await controller.SelectPresetQuestions(
            1,
            new List<int> { 1 });

        Assert.IsType<NotFoundResult>(result);

        await repository.DidNotReceive().SetPresetQuestion(
            Arg.Any<int>(),
            Arg.Any<IEnumerable<int>>());
    }

    // Negative: An unidentified user cannot change preset-question links.
    [Fact]
    public async Task SelectPresetQuestions_NoUser_ReturnsChallenge()
    {
        var repository = Substitute.For<IGameRepository>();

        var controller = CreateGameController(repository, null);

        controller.HttpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity());

        var result = await controller.SelectPresetQuestions(
            1,
            new List<int> { 1 });

        Assert.IsType<ChallengeResult>(result);

        await repository.DidNotReceive().SetPresetQuestion(
            Arg.Any<int>(),
            Arg.Any<IEnumerable<int>>());
    }
}
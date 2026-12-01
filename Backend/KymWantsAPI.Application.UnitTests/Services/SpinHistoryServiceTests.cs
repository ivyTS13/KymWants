using FluentAssertions;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Exceptions;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Application.Services;
using KymWantsAPI.Application.Validators;
using KymWantsAPI.Domain.Models;
using NSubstitute;
using Xunit;

namespace KymWantsAPI.Application.UnitTests.Services
{
    public class SpinHistoryServiceTests
    {
        private readonly ISpinHistoryRepository _repo = Substitute.For<ISpinHistoryRepository>();
        private readonly SpinHistoryService _sut;
        private readonly Guid _owner = Guid.NewGuid();
        private readonly Guid _other = Guid.NewGuid();

        public SpinHistoryServiceTests()
        {
            _sut = new SpinHistoryService(_repo, new RecordSpinHistoryDtoValidator());
        }

        [Fact]
        public async Task Record_SavesEntry_AndReturnsDto()
        {
            _repo.AddAsync(Arg.Any<SpinHistory>(), Arg.Any<CancellationToken>())
                 .Returns(ci => ci.Arg<SpinHistory>());

            var dishId = Guid.NewGuid();
            var result = await _sut.RecordAsync(new RecordSpinHistoryDto(dishId, null, "  Bun Bo Hue  ", "Main Course"), _owner);

            result.DishName.Should().Be("Bun Bo Hue");
            result.DishId.Should().Be(dishId);
            await _repo.Received(1).AddAsync(
                Arg.Is<SpinHistory>(s => s.UserId == _owner && s.DishName == "Bun Bo Hue"),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetMyHistory_ClampsLimit()
        {
            _repo.GetRecentByUserAsync(_owner, 50, Arg.Any<CancellationToken>())
                 .Returns(new List<SpinHistory>());

            await _sut.GetMyHistoryAsync(_owner, 999);

            await _repo.Received(1).GetRecentByUserAsync(_owner, 50, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task Delete_Throws_Forbidden_WhenNotOwner()
        {
            var entry = new SpinHistory { Id = Guid.NewGuid(), UserId = _owner, DishName = "Pho" };
            _repo.GetByIdAsync(entry.Id, Arg.Any<CancellationToken>()).Returns(entry);

            var act = () => _sut.DeleteAsync(entry.Id, _other);

            await act.Should().ThrowAsync<ForbiddenException>();
            await _repo.DidNotReceive().DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task Delete_Throws_NotFound_WhenMissing()
        {
            _repo.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((SpinHistory?)null);

            var act = () => _sut.DeleteAsync(Guid.NewGuid(), _owner);

            await act.Should().ThrowAsync<NotFoundException>();
        }
    }
}

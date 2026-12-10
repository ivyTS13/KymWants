using FluentValidation;
using KymWantsAPI.Application.DTOs;

namespace KymWantsAPI.Application.Validators
{
    public class CreateCollectionDtoValidator : AbstractValidator<CreateCollectionDto>
    {
        public CreateCollectionDtoValidator()
        {
            RuleFor(x => x.Name)
                .NotEmpty().WithMessage("Collection name is required.")
                .MaximumLength(100).WithMessage("Collection name must not exceed 100 characters.");
        }
    }

    public class UpdateCollectionDtoValidator : AbstractValidator<UpdateCollectionDto>
    {
        public UpdateCollectionDtoValidator()
        {
            RuleFor(x => x.Name)
                .NotEmpty().WithMessage("Collection name is required.")
                .MaximumLength(100).WithMessage("Collection name must not exceed 100 characters.");
        }
    }

    public class CreateCollectionFromListDtoValidator : AbstractValidator<CreateCollectionFromListDto>
    {
        public CreateCollectionFromListDtoValidator()
        {
            RuleFor(x => x.Name)
                .NotEmpty().WithMessage("Collection name is required.")
                .MaximumLength(100).WithMessage("Collection name must not exceed 100 characters.");

            RuleFor(x => x.Dishes)
                .NotEmpty().WithMessage("At least one dish is required.")
                .Must(d => d.Count <= 50).WithMessage("Cannot bulk-create more than 50 dishes at once.");

            RuleForEach(x => x.Dishes).ChildRules(dish =>
            {
                dish.RuleFor(d => d.Name)
                    .NotEmpty().WithMessage("Dish name is required.")
                    .MaximumLength(150).WithMessage("Dish name must not exceed 150 characters.");

                dish.RuleFor(d => d.CategoryId)
                    .GreaterThan(0).WithMessage("Valid Category ID is required.");

                dish.RuleFor(d => d.Description)
                    .MaximumLength(1000).WithMessage("Description must not exceed 1000 characters.");

                dish.RuleFor(d => d.PriceTier)
                    .InclusiveBetween((short)1, (short)3)
                    .When(d => d.PriceTier.HasValue)
                    .WithMessage("Price tier must be between 1 and 3.");

                dish.RuleFor(d => d.PrepMinutes)
                    .InclusiveBetween(1, 480)
                    .When(d => d.PrepMinutes.HasValue)
                    .WithMessage("Prep time must be between 1 and 480 minutes.");
            });
        }
    }

    public class CreateDishDtoValidator : AbstractValidator<CreateDishDto>
    {
        public CreateDishDtoValidator()
        {
            RuleFor(x => x.Name)
                .NotEmpty().WithMessage("Dish name is required.")
                .MaximumLength(150).WithMessage("Dish name must not exceed 150 characters.");

            RuleFor(x => x.CategoryId)
                .GreaterThan(0).WithMessage("Valid Category ID is required.");

            RuleFor(x => x.CollectionId)
                .NotEmpty().WithMessage("Collection ID is required.");

            RuleFor(x => x.Description)
                .MaximumLength(1000).WithMessage("Description must not exceed 1000 characters.");

            RuleFor(x => x.PriceTier)
                .InclusiveBetween((short)1, (short)3)
                .When(x => x.PriceTier.HasValue)
                .WithMessage("Price tier must be between 1 and 3.");

            RuleFor(x => x.PrepMinutes)
                .InclusiveBetween(1, 480)
                .When(x => x.PrepMinutes.HasValue)
                .WithMessage("Prep time must be between 1 and 480 minutes.");

            RuleFor(x => x.Tags)
                .Must(tags => tags == null || tags.Count <= 10)
                .WithMessage("A dish can have at most 10 tags.");

            RuleForEach(x => x.Tags)
                .MaximumLength(30).WithMessage("Each tag must not exceed 30 characters.");
        }
    }

    public class UpdateDishDtoValidator : AbstractValidator<UpdateDishDto>
    {
        public UpdateDishDtoValidator()
        {
            RuleFor(x => x.Name)
                .NotEmpty().WithMessage("Dish name is required.")
                .MaximumLength(150).WithMessage("Dish name must not exceed 150 characters.");

            RuleFor(x => x.CategoryId)
                .GreaterThan(0).WithMessage("Valid Category ID is required.");

            RuleFor(x => x.Description)
                .MaximumLength(1000).WithMessage("Description must not exceed 1000 characters.");

            RuleFor(x => x.PriceTier)
                .InclusiveBetween((short)1, (short)3)
                .When(x => x.PriceTier.HasValue)
                .WithMessage("Price tier must be between 1 and 3.");

            RuleFor(x => x.PrepMinutes)
                .InclusiveBetween(1, 480)
                .When(x => x.PrepMinutes.HasValue)
                .WithMessage("Prep time must be between 1 and 480 minutes.");

            RuleFor(x => x.Tags)
                .Must(tags => tags == null || tags.Count <= 10)
                .WithMessage("A dish can have at most 10 tags.");

            RuleForEach(x => x.Tags)
                .MaximumLength(30).WithMessage("Each tag must not exceed 30 characters.");
        }
    }

    public class RecordSpinHistoryDtoValidator : AbstractValidator<RecordSpinHistoryDto>
    {
        public RecordSpinHistoryDtoValidator()
        {
            RuleFor(x => x.DishName)
                .NotEmpty().WithMessage("Dish name is required.")
                .MaximumLength(150).WithMessage("Dish name must not exceed 150 characters.");

            RuleFor(x => x.CategoryName)
                .MaximumLength(100).WithMessage("Category name must not exceed 100 characters.");
        }
    }

    public class ChatRequestDtoValidator : AbstractValidator<ChatRequestDto>
    {
        public ChatRequestDtoValidator()
        {
            RuleFor(x => x.Question)
                .NotEmpty().WithMessage("Question cannot be empty.")
                .MaximumLength(1000).WithMessage("Question must not exceed 1000 characters.");
        }
    }

    public class ConciergeRecommendRequestDtoValidator : AbstractValidator<ConciergeRecommendRequestDto>
    {
        public ConciergeRecommendRequestDtoValidator()
        {
            RuleFor(x => x.Prompt)
                .NotEmpty().WithMessage("Prompt cannot be empty.")
                .MaximumLength(1000).WithMessage("Prompt must not exceed 1000 characters.");
        }
    }

    public class GenerateCollectionRequestDtoValidator : AbstractValidator<GenerateCollectionRequestDto>
    {
        public GenerateCollectionRequestDtoValidator()
        {
            RuleFor(x => x.Prompt)
                .NotEmpty().WithMessage("Prompt cannot be empty.")
                .MaximumLength(1000).WithMessage("Prompt must not exceed 1000 characters.");

            RuleFor(x => x.DishCount)
                .InclusiveBetween(3, 15).WithMessage("Dish count must be between 3 and 15.");
        }
    }
}

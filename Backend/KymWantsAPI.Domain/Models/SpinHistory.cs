using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KymWantsAPI.Domain.Models
{
    [Table("spin_histories")]
    public class SpinHistory
    {
        [Key]
        [Column("id")]
        public Guid Id { get; set; }

        [Column("user_id")]
        public Guid UserId { get; set; }

        [ForeignKey("UserId")]
        public User User { get; set; } = null!;

        [Column("dish_id")]
        public Guid? DishId { get; set; }

        [ForeignKey("DishId")]
        public Dish? Dish { get; set; }

        [Column("collection_id")]
        public Guid? CollectionId { get; set; }

        [Column("dish_name", TypeName = "character varying")]
        [Required]
        [StringLength(150)]
        public string DishName { get; set; } = string.Empty;

        [Column("category_name", TypeName = "character varying")]
        [StringLength(100)]
        public string? CategoryName { get; set; }

        [Column("accepted_at_utc")]
        public DateTime AcceptedAtUtc { get; set; } = DateTime.UtcNow;
    }
}

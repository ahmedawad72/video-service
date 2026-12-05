namespace VideoService.Application.Errors;

// تصنيف مستقل عن HTTP؛ طبقة النقل وحدها تختار StatusCode.
public enum FailureKind { Validation, NotFound, Conflict, Gone, PayloadTooLarge, Unprocessable }

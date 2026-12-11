! Runtime demo: a small program that goes through everything the runtime supports in phase 1.
! The hand-written C++ translation is in main.cpp; run.sh runs both and compares the outputs.
program demo
  implicit none
  integer :: n, i, j
  real :: v(0:4)                  ! an array with lower bound 0
  real :: m(2, 3)                 ! a 2D array, column-major in memory
  double precision :: avg
  logical :: ok
  character(len=5) :: name        ! a fixed-length string

  ! READ: every READ starts on a new line, and values may span several lines
  read *, n
  if (n <= 0) then
    print *, 'n mora biti pozitivan'
    stop 1                        ! exit code 1
  end if
  read *, v
  read *, name

  ! 2D array: printed by columns
  do j = 1, 3
    do i = 1, 2
      m(i, j) = 10 * i + j
    end do
  end do
  print *, 'm:', m

  ! The subroutine modifies the array through a reference, the function only reads it
  call scale(v, n)
  print *, 'v * n:', v
  avg = mean(v)
  print *, 'prosek:', avg

  ! REAL has ~7 digits, DOUBLE PRECISION ~16
  print *, 'real, double:', 1.0 / 3.0, 1.0d0 / 3.0d0

  ! Operator **
  print *, 'stepeni:', 2**10, 2**(-1), 1.5**2, 2.0**0.5

  ! Strings: padding with blanks, truncation, comparison ignoring trailing blanks, concatenation
  ok = name == 'Ana'
  print *, 'ime: [', name, '] isto kao Ana: ', ok
  name = 'Aleksandra'
  print *, 'odseceno: [', name, ']'
  print *, 'spojeno: ', 'Fort' // 'ran'

contains

  subroutine scale(x, factor)
    real, intent(inout) :: x(0:4)
    integer, intent(in) :: factor
    integer :: k
    do k = 0, 4
      x(k) = x(k) * factor
    end do
  end subroutine scale

  double precision function mean(x)
    real, intent(in) :: x(0:4)
    integer :: k
    mean = 0.0d0
    do k = 0, 4
      mean = mean + x(k)
    end do
    mean = mean / 5
  end function mean

end program demo
